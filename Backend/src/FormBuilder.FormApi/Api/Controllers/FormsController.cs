using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.Forms;
using static FormBuilder.FormApi.Commands.Forms.FormRules;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Pdf;

namespace FormBuilder.FormApi.Api;

[ApiController]
[Route("api/forms")]
[Tags("Forms")]
[Consumes("application/json")]
public sealed class FormsController : ControllerBase
{
    [HttpGet]
    [EndpointName("ListForms")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<FormDto>>> List([FromQuery] FormListQuery query, TenantDbContext db) =>
        TypedResults.Ok(await WithType(db).OwnedBy(User).Filter(query).Sort(query).ToPageAsync(query, FormDto.From));

    // Per type, including the types without forms: a page of forms cannot be counted by the client.
    [HttpGet("counts")]
    [EndpointName("CountForms")]
    public async Task<Ok<List<FormCountDto>>> Counts(TenantDbContext db) =>
        TypedResults.Ok(await FormQueries.Counts(db.FormTypes.OwnedBy(User), db).ToListAsync());

    [HttpPost]
    [EndpointName("CreateForm")]
    public async Task<Results<Created<FormDto>, ValidationProblem>> Create(CreateFormRequest req, CommandDispatcher commands) =>
        FormQueries.Created(await commands.Send(new CreateForm(req.FormTypeId!.Value, req.Name, req.Answers, req.Metrics, new Creator.Owner(User))));

    [HttpGet("{id:guid}")]
    [EndpointName("GetForm")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<FormDto>, ProblemHttpResult>> Get(Guid id, TenantDbContext db) =>
        await WithType(db).OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id) is { } q
            ? TypedResults.Ok(FormDto.From(q))
            : ApiResults.NotFound(FormQueries.Model);

    [HttpPatch("{id:guid}")]
    [EndpointName("UpdateForm")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<FormDto>, ProblemHttpResult, ValidationProblem>> Update(Guid id, UpdateFormRequest req, CommandDispatcher commands) =>
        (await commands.Send(new UpdateForm(id, req.FormTypeId, req.Name, req.Answers, req.Metrics, User))).ToHttp(TypedResults.Ok);

    [HttpDelete("{id:guid}")]
    [EndpointName("DeleteForm")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<NoContent, ProblemHttpResult>> Delete(Guid id, CommandDispatcher commands) =>
        (await commands.Send(new DeleteForm(id, User))).ToHttpOrProblem(_ => TypedResults.NoContent());

    [HttpGet("{id:guid}/pdf")]
    [EndpointName("GetFormPdf")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    public async Task<Results<FileContentHttpResult, ProblemHttpResult>> Pdf(Guid id, TenantDbContext db, TimeProvider time)
    {
        var q = await WithType(db).OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id);
        if (q is null) return ApiResults.NotFound(FormQueries.Model);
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
    }
}

[ApiController]
[Route("api/tenants/{tenant:guid}/forms")]
[Tags("Forms")]
[Consumes("application/json")]
[AllowAnonymous]
[ProducesProblem(StatusCodes.Status404NotFound)]
public sealed class PublicFormsController : ControllerBase
{
    // Everyone gets the same public page: the share token until the form is submitted,
    // never the answers (FormDto.ForVisitor).
    [HttpGet]
    [EndpointName("ListPublicForms")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<FormDto>>> List([FromQuery] FormListQuery query, CurrentTenant tenant, TenantDbContext db) =>
        TypedResults.Ok(await WithType(db).PublicIn(tenant.Id).Filter(query).Sort(query).ToPageAsync(query, FormDto.ForVisitor));

    [HttpGet("counts")]
    [EndpointName("CountPublicForms")]
    public async Task<Ok<List<FormCountDto>>> Counts(CurrentTenant tenant, TenantDbContext db) =>
        TypedResults.Ok(await FormQueries.Counts(db.FormTypes.PublicIn(tenant.Id), db).ToListAsync());

    // Anyone may create a form of a public type. It belongs to the owner of the type.
    [HttpPost]
    [EndpointName("CreatePublicForm")]
    [EnableRateLimiting(VisitorLimits.WritePolicy)]
    [ProducesProblem(StatusCodes.Status429TooManyRequests)]
    public async Task<Results<Created<FormDto>, ValidationProblem>> Create(CreateFormRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
        FormQueries.Created(await commands.Send(new CreateForm(req.FormTypeId!.Value, req.Name, req.Answers, req.Metrics, new Creator.Visitor(tenant.Id))));

    // The share token of a form of a private type works only for its owner (ReachableIn).
    // Everyone could read the other tokens while the form was open, so after the submit it no
    // longer opens the answers for anyone but the owner.
    [HttpGet("by-token/{token:guid}")]
    [EndpointName("GetFormByToken")]
    public async Task<Results<Ok<FormDto>, ProblemHttpResult>> GetByToken(Guid token, CurrentTenant tenant, TenantDbContext db) =>
        await WithType(db).ReachableIn(tenant.Id, User).FirstOrDefaultAsync(x => x.ShareToken == token) is { } q
            ? TypedResults.Ok(q.SubmittedAt is null || User.IsIn(tenant.Id) ? FormDto.From(q) : FormDto.ForVisitor(q))
            : ApiResults.NotFound(FormQueries.Model);

    // A visitor renames the form they created on the public page. The token of an owner's form cannot: its
    // respondent was asked to answer, not to change the owner's list.
    [HttpPatch("by-token/{token:guid}")]
    [EndpointName("RenameFormByToken")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<Results<Ok<FormDto>, ProblemHttpResult>> Rename(Guid token, RenameRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
        (await commands.Send(new RenameFormByToken(token, req.Name, tenant.Id, User))).ToHttpOrProblem(TypedResults.Ok);

    // Latest submitted answers for the same type, used to pre-fill repeat assessments.
    // Only for the owner: they are another person's answers, and everyone has the token of an
    // open form. Forms created by visitors never supply them.
    [HttpGet("by-token/{token:guid}/prior-answers")]
    [EndpointName("GetPriorAnswers")]
    public async Task<Results<Ok<PriorAnswersDto>, ProblemHttpResult>> PriorAnswers(Guid token, CurrentTenant tenant, TenantDbContext db)
    {
        var current = await WithType(db).ReachableIn(tenant.Id, User).FirstOrDefaultAsync(x => x.ShareToken == token);
        if (current is null) return ApiResults.NotFound(FormQueries.Model);
        if (!User.IsIn(tenant.Id)) return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse("{}")));

        var prior = await db.Forms
            .Where(x => x.FormTypeId == current.FormTypeId && x.SubmittedAt != null && x.Id != current.Id && !x.CreatedByVisitor)
            .OrderByDescending(x => x.SubmittedAt)
            .Select(x => x.AnswersJson)
            .FirstOrDefaultAsync();
        return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse(prior ?? "{}")));
    }

    // The body is optional: a submit without one stores empty answers.
    [HttpPatch("by-token/{token:guid}/submit")]
    [RequestSizeLimit(RespondentLimits.SubmitBytes)]
    [EndpointName("SubmitForm")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<Results<Ok<FormDto>, ProblemHttpResult>> Submit(
        Guid token, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SubmitFormRequest? req, CurrentTenant tenant, CommandDispatcher commands) =>
        (await commands.Send(new SubmitForm(token, req?.Answers, req?.Metrics, tenant.Id, User))).ToHttpOrProblem(TypedResults.Ok);
}

public static class FormQueries
{
    public const string Model = "Form";

    public static IQueryable<FormCountDto> Counts(IQueryable<FormType> types, TenantDbContext db) =>
        types.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new FormCountDto(x.Id, x.Title, db.Forms.Count(f => f.FormTypeId == x.Id)));

    public static Results<Created<FormDto>, ValidationProblem> Created(CommandResult<FormDto> result) =>
        result.ToHttpOrInvalid(form => TypedResults.Created($"/api/forms/{form.Id}", form));
}
