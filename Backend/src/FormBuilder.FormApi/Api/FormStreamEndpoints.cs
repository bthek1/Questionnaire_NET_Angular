using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;

namespace FormBuilder.FormApi.Api;

// Server-Sent Events: tells an open form that someone changed it. The browser then loads the
// new events with GET .../events?after=, which decides who may see what.
public static class FormStreamEndpoints
{
    public const string Changed = "changed";
    public const string Ping = "ping";

    public static void MapFormStreamEndpoints(this IEndpointRouteBuilder app) =>
        app.MapTenantGroup("/forms").MapGet("by-token/{token:guid}/events/stream",
            async Task<Results<ServerSentEventsResult<FormSignalDto>, NoContent, ProblemHttpResult>> (
                Guid token, HttpContext http, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db, FormStreams streams, IHostApplicationLifetime lifetime) =>
        {
            var formId = await db.Forms.ReachableIn(tenant.Id, user).Where(x => x.ShareToken == token).Select(x => (Guid?)x.Id).FirstOrDefaultAsync();
            if (formId is not { } id) return ApiResults.NotFound("Form");

            if (streams.Subscribe(tenant.Id, id) is not { } stream)
                return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "Too many people have this form open for live updates.");
            // Not a using block in Stream(): that never runs when the browser is already gone.
            http.Response.RegisterForDispose(stream);

            // Read after subscribing, so a change between the two is in one of them.
            var now = await db.Forms.Where(x => x.Id == id)
                .Select(x => new { x.SubmittedAt, Seq = db.RespondentEvents.Where(e => e.FormId == id).Max(e => e.Seq) })
                .FirstOrDefaultAsync();
            // 204 tells EventSource to stop reconnecting: a submitted form never changes again.
            if (now is null || now.SubmittedAt is not null) return TypedResults.NoContent();

            http.Response.Headers["X-Accel-Buffering"] = "no";
            return TypedResults.ServerSentEvents(
                Stream(stream, now.Seq ?? -1, streams.Heartbeat, lifetime.ApplicationStopping, http.RequestAborted));
        })
            .WithName("StreamFormEventsByToken")
            .WithTags("Form events")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    // Without `stopping`, every open form would hold up an API shutdown until its timeout.
    private static async IAsyncEnumerable<SseItem<FormSignalDto>> Stream(
        FormStreams.Subscription stream, int seq, TimeSpan heartbeat, CancellationToken stopping,
        [EnumeratorCancellation] CancellationToken aborted)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stopping, aborted);
        yield return new(new FormSignalDto(seq, false), Changed);
        while (true)
        {
            var signal = await stream.NextAsync(heartbeat, ended.Token);
            if (ended.IsCancellationRequested) yield break;
            yield return signal is null
                ? new(new FormSignalDto(null, false), Ping)
                : new(new FormSignalDto(signal.Seq, signal.Submitted), Changed);
            if (signal is { Submitted: true }) yield break;
        }
    }
}
