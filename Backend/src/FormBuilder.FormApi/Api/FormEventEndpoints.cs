using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.FormEvents;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;

namespace FormBuilder.FormApi.Api;

// The respondent's interaction log. See Frontend/src/app/lib/form-events.ts for the
// event types and how they fold into answers.
public static class FormEventEndpoints
{
    private const string Model = "Form";

    public static void MapFormEventEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/forms").WithTags("Form events");
        var open = app.MapTenantGroup("/forms").WithTags("Form events");

        // `after` returns only later events: an open form loads what other people changed
        // with it, after a signal from the stream (FormStreamEndpoints).
        // After the submit the answers are the owner's. Anyone else gets only the `completed`
        // event, which holds none, so a page that is still open learns that the form is closed.
        open.MapGet("by-token/{token:guid}/events", async Task<Results<Ok<List<FormEventDto>>, ProblemHttpResult>> (Guid token, int? after, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db, VisitorIdentity visitor) =>
        {
            var form = await db.Forms.ReachableIn(tenant.Id, user).Where(x => x.ShareToken == token)
                .Select(x => new { x.Id, x.SubmittedAt }).FirstOrDefaultAsync();
            if (form is null) return ApiResults.NotFound(Model);

            var events = await List(db, form.Id, after ?? -1);
            if (form.SubmittedAt is not null && !user.IsIn(tenant.Id))
                events.RemoveAll(e => e.Type != "completed");
            return TypedResults.Ok(events.ConvertAll(e => FormEventDto.ForRespondent(e, visitor.Current)));
        })
            .WithName("ListFormEventsByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("{id:guid}/events", async Task<Results<Ok<List<FormEventDto>>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db, VisitorIdentity visitor) =>
            await db.Forms.OwnedBy(user).AnyAsync(x => x.Id == id)
                ? TypedResults.Ok((await List(db, id)).ConvertAll(e => FormEventDto.ForOwner(e, user.TenantId(), visitor.Current)))
                : ApiResults.NotFound(Model))
            .WithName("ListFormEvents")
            .ProducesProblem(StatusCodes.Status404NotFound);

        open.MapPost("by-token/{token:guid}/events", async Task<Results<NoContent, ProblemHttpResult, ValidationProblem>> (Guid token, AppendFormEventsRequest req, CurrentTenant tenant, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new AppendFormEvents(token, req.Events!, tenant.Id, user))).ToHttp(_ => TypedResults.NoContent()))
            .WithName("AppendFormEvents")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static Task<List<FormEvent>> List(TenantDbContext db, Guid formId, int after = -1) =>
        db.RespondentEvents.AsNoTracking().Where(x => x.FormId == formId && x.Seq > after).OrderBy(x => x.Seq).ToListAsync();
}
