using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.Forms;
using static FormBuilder.FormApi.Commands.Forms.FormRules;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;
using FormBuilder.FormApi.Messaging;
using FormBuilder.FormApi.Pdf;

namespace FormBuilder.FormApi.Api;

public static class FormEndpoints
{
    private const string Model = "Form";

    public static void MapFormEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/forms").WithTags("Forms");

        var open = app.MapTenantGroup("/forms").WithTags("Forms");

        g.MapGet("", async ([AsParameters] FormListQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await WithType(db).OwnedBy(user).Filter(query).Sort(query).ToPageAsync(query, FormDto.From))
            .WithName("ListForms")
            .ProducesValidationProblem();

        // Everyone gets the same public page: the share token until the form is submitted,
        // never the answers (FormDto.ForVisitor).
        open.MapGet("", async ([AsParameters] FormListQuery query, CurrentTenant tenant, TenantDbContext db) =>
            await WithType(db).PublicIn(tenant.Id).Filter(query).Sort(query).ToPageAsync(query, FormDto.ForVisitor))
            .WithName("ListPublicForms")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Per type, including the types without forms: a page of forms cannot be counted by the client.
        g.MapGet("counts", async (ClaimsPrincipal user, TenantDbContext db) =>
            await Counts(db.FormTypes.OwnedBy(user), db).ToListAsync())
            .WithName("CountForms");

        open.MapGet("counts", async (CurrentTenant tenant, TenantDbContext db) =>
            await Counts(db.FormTypes.PublicIn(tenant.Id), db).ToListAsync())
            .WithName("CountPublicForms")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPost("", async Task<Results<Created<FormDto>, ValidationProblem>> (CreateFormRequest req, ClaimsPrincipal user, CommandDispatcher commands) =>
            Created(await commands.Send(new CreateForm(req.FormTypeId!.Value, req.Name, req.Answers, req.Metrics, new Creator.Owner(user)))))
            .WithName("CreateForm")
            .ProducesValidationProblem();

        // Anyone may create a form of a public type. It belongs to the owner of the type.
        open.MapPost("", async Task<Results<Created<FormDto>, ValidationProblem>> (CreateFormRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
            Created(await commands.Send(new CreateForm(req.FormTypeId!.Value, req.Name, req.Answers, req.Metrics, new Creator.Visitor(tenant.Id)))))
            .WithName("CreatePublicForm")
            .AllowAnonymous()
            .RequireRateLimiting(VisitorLimits.WritePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await WithType(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } q
                ? TypedResults.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model))
            .WithName("GetForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateFormRequest req, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new UpdateForm(id, req.FormTypeId, req.Name, req.Answers, req.Metrics, user))).ToHttp(TypedResults.Ok))
            .WithName("UpdateForm")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new DeleteForm(id, user))).ToHttpOrProblem(_ => TypedResults.NoContent()))
            .WithName("DeleteForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("{id:guid}/pdf", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db, TimeProvider time) =>
        {
            var q = await WithType(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            byte[] pdf;
            try
            {
                pdf = ResponsePdf.Generate(q.FormType, q);
            }
            catch (InvalidOperationException e)
            {
                return ApiResults.BadRequest(e.Message);
            }
            return TypedResults.File(pdf, "application/pdf", ResponsePdf.FileName(q.FormType.Title, time.GetUtcNow().UtcDateTime));
        })
            .WithName("GetFormPdf")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        // The share token of a form of a private type works only for its owner (ReachableIn).
        // Everyone could read the other tokens while the form was open, so after the submit it no
        // longer opens the answers for anyone but the owner.
        open.MapGet("by-token/{token:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db) =>
            await WithType(db).ReachableIn(tenant.Id, user).FirstOrDefaultAsync(x => x.ShareToken == token) is { } q
                ? TypedResults.Ok(q.SubmittedAt is null || user.IsIn(tenant.Id) ? FormDto.From(q) : FormDto.ForVisitor(q))
                : ApiResults.NotFound(Model))
            .WithName("GetFormByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // A visitor renames the form they created on the public page. The token of an owner's form cannot: its
        // respondent was asked to answer, not to change the owner's list.
        open.MapPatch("by-token/{token:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, RenameRequest req, CurrentTenant tenant, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new RenameFormByToken(token, req.Name, tenant.Id, user))).ToHttpOrProblem(TypedResults.Ok))
            .WithName("RenameFormByToken")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Latest submitted answers for the same type, used to pre-fill repeat assessments.
        // Only for the owner: they are another person's answers, and everyone has the token of an
        // open form. Forms created by visitors never supply them.
        open.MapGet("by-token/{token:guid}/prior-answers", async Task<Results<Ok<PriorAnswersDto>, ProblemHttpResult>> (Guid token, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var current = await WithType(db).ReachableIn(tenant.Id, user).FirstOrDefaultAsync(x => x.ShareToken == token);
            if (current is null) return ApiResults.NotFound(Model);
            if (!user.IsIn(tenant.Id)) return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse("{}")));

            var prior = await db.Forms
                .Where(x => x.FormTypeId == current.FormTypeId && x.SubmittedAt != null && x.Id != current.Id && !x.CreatedByVisitor)
                .OrderByDescending(x => x.SubmittedAt)
                .Select(x => x.AnswersJson)
                .FirstOrDefaultAsync();
            return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse(prior ?? "{}")));
        })
            .WithName("GetPriorAnswers")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        open.MapPatch("by-token/{token:guid}/submit", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, SubmitFormRequest? req, CurrentTenant tenant, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new SubmitForm(token, req?.Answers, req?.Metrics, tenant.Id, user))).ToHttpOrProblem(TypedResults.Ok))
            .WithName("SubmitForm")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    public static IQueryable<FormCountDto> Counts(IQueryable<FormType> types, TenantDbContext db) =>
        types.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new FormCountDto(x.Id, x.Title, db.Forms.Count(f => f.FormTypeId == x.Id)));

    private static Results<Created<FormDto>, ValidationProblem> Created(CommandResult<FormDto> result) =>
        result.ToHttpOrInvalid(form => TypedResults.Created($"/api/forms/{form.Id}", form));
}
