using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.Respondents;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;

namespace FormBuilder.FormApi.Api;

// The respondent's interaction log: one command per interaction (issue #31). See
// Frontend/forms/src/app/lib/respondent-commands.ts for the commands and how they fold into answers.
[ApiController]
[Route("api/forms")]
[Tags("Respondent commands")]
public sealed class RespondentCommandsController : ControllerBase
{
    [HttpGet("{id:guid}/commands")]
    [EndpointName("ListRespondentCommands")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<List<RespondentCommandDto>>, ProblemHttpResult>> List(Guid id, TenantDbContext db, VisitorIdentity visitor) =>
        await db.Forms.OwnedBy(User).AnyAsync(x => x.Id == id)
            ? TypedResults.Ok((await RespondentQueries.List(db, id)).ConvertAll(e => RespondentCommandDto.ForOwner(e, User.TenantId(), visitor.Current)))
            : ApiResults.NotFound(RespondentQueries.Model);
}

[ApiController]
[Route("api/tenants/{tenant:guid}/forms/by-token/{token:guid}/commands")]
[Tags("Respondent commands")]
[Consumes("application/json")]
[AllowAnonymous]
[ProducesProblem(StatusCodes.Status404NotFound)]
public sealed class PublicRespondentCommandsController : ControllerBase
{
    public const string Changed = "changed";
    public const string Ping = "ping";

    // `after` returns only later commands: an open form loads what other people changed
    // with it, after a signal from the stream (Stream below).
    // After the submit the answers are the owner's. Anyone else gets only the CompleteForm
    // command, which holds none, so a page that is still open learns that the form is closed.
    [HttpGet]
    [EndpointName("ListRespondentCommandsByToken")]
    public async Task<Results<Ok<List<RespondentCommandDto>>, ProblemHttpResult>> List(Guid token, int? after, CurrentTenant tenant, TenantDbContext db, VisitorIdentity visitor)
    {
        var form = await db.Forms.ReachableIn(tenant.Id, User).Where(x => x.ShareToken == token)
            .Select(x => new { x.Id, x.SubmittedAt }).FirstOrDefaultAsync();
        if (form is null) return ApiResults.NotFound(RespondentQueries.Model);

        var commands = await RespondentQueries.List(db, form.Id, after ?? -1);
        if (form.SubmittedAt is not null && !User.IsIn(tenant.Id))
            commands.RemoveAll(e => e.Command != RespondentCommands.Complete);
        return TypedResults.Ok(commands.ConvertAll(e => RespondentCommandDto.ForRespondent(e, visitor.Current)));
    }

    [HttpPost]
    [EndpointName("AppendRespondentCommands")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> Append(Guid token, AppendRespondentCommandsRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
        (await commands.Send(new AppendRespondentCommands(token, req.Commands!, tenant.Id, User))).ToHttp(_ => TypedResults.NoContent());

    // Server-Sent Events: tells an open form that someone changed it. The browser then loads the
    // new commands with GET .../commands?after=, which decides who may see what.
    [HttpGet("stream")]
    [EndpointName("StreamRespondentCommandsByToken")]
    [ProducesProblem(StatusCodes.Status503ServiceUnavailable)]
    public async Task<Results<ServerSentEventsResult<FormSignalDto>, NoContent, ProblemHttpResult>> Stream(
        Guid token, CurrentTenant tenant, TenantDbContext db, FormStreams streams, IHostApplicationLifetime lifetime)
    {
        var formId = await db.Forms.ReachableIn(tenant.Id, User).Where(x => x.ShareToken == token).Select(x => (Guid?)x.Id).FirstOrDefaultAsync();
        if (formId is not { } id) return ApiResults.NotFound(RespondentQueries.Model);

        if (streams.Subscribe(tenant.Id, id) is not { } stream)
            return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                detail: "Too many people have this form open for live updates.");
        // Not a using block in Signals(): that never runs when the browser is already gone.
        HttpContext.Response.RegisterForDispose(stream);

        // Read after subscribing, so a change between the two is in one of them.
        var now = await db.Forms.Where(x => x.Id == id)
            .Select(x => new { x.SubmittedAt, Seq = db.RespondentLog.Where(e => e.EntityId == id).Max(e => e.Seq) })
            .FirstOrDefaultAsync();
        // 204 tells EventSource to stop reconnecting: a submitted form never changes again.
        if (now is null || now.SubmittedAt is not null) return TypedResults.NoContent();

        HttpContext.Response.Headers["X-Accel-Buffering"] = "no";
        return TypedResults.ServerSentEvents(
            Signals(stream, now.Seq ?? -1, streams.Heartbeat, lifetime.ApplicationStopping, HttpContext.RequestAborted));
    }

    // Without `stopping`, every open form would hold up an API shutdown until its timeout.
    private static async IAsyncEnumerable<SseItem<FormSignalDto>> Signals(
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

public static class RespondentQueries
{
    public const string Model = "Form";

    public static Task<List<CommandLogEntry>> List(TenantDbContext db, Guid formId, int after = -1) =>
        db.RespondentLog.AsNoTracking().Where(x => x.EntityId == formId && x.Seq > after).OrderBy(x => x.Seq).ToListAsync();
}

// The routes before issue #31 Phase 3. A page loaded before then still calls them; 410 tells it
// to reload, rather than taking events that the new page would not understand.
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class OldFormEventsController : ControllerBase
{
    public const string Reload = "This page is out of date. Reload it to go on.";

    [HttpGet("api/forms/{id:guid}/events")]
    [HttpGet("api/tenants/{tenant:guid}/forms/by-token/{token:guid}/events")]
    [HttpPost("api/tenants/{tenant:guid}/forms/by-token/{token:guid}/events")]
    [HttpGet("api/tenants/{tenant:guid}/forms/by-token/{token:guid}/events/stream")]
    public ProblemHttpResult Gone() => TypedResults.Problem(statusCode: StatusCodes.Status410Gone, detail: Reload);
}
