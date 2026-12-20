using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.FormTypes;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

[ApiController]
[Route("api/form-types")]
[Tags("Form types")]
[Consumes("application/json")]
public sealed class FormTypesController : ControllerBase
{
    private const string Model = "Form type";

    [HttpGet]
    [EndpointName("ListFormTypes")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<FormTypeDto>>> List([FromQuery] TypeListQuery query, TenantDbContext db) =>
        TypedResults.Ok(await db.FormTypes.AsNoTracking().OwnedBy(User).Filter(query).Sort(query).ToPageAsync(query, FormTypeDto.From));

    // Every type to create from, for a dropdown, so it has no pages.
    [HttpGet("options")]
    [EndpointName("ListFormTypeOptions")]
    public async Task<Ok<List<TypeOptionDto>>> Options(TenantDbContext db) =>
        TypedResults.Ok(await FormTypeQueries.Options(db.FormTypes.OwnedBy(User)).ToListAsync());

    [HttpPost]
    [EndpointName("CreateFormType")]
    [ProducesValidationProblem]
    public async Task<Created<FormTypeDto>> Create(CreateFormTypeRequest req, CommandDispatcher commands) =>
        (await commands.Send(new CreateFormType(req.Title!, req.FormJson, req.IsPublic, User)))
            .OrThrow(type => TypedResults.Created($"/api/form-types/{type.Id}", type));

    [HttpGet("{id:guid}")]
    [EndpointName("GetFormType")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<FormTypeDto>, ProblemHttpResult>> Get(Guid id, TenantDbContext db) =>
        await db.FormTypes.AsNoTracking().OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id) is { } type
            ? TypedResults.Ok(FormTypeDto.From(type))
            : ApiResults.NotFound(Model);

    [HttpPatch("{id:guid}")]
    [EndpointName("UpdateFormType")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<FormTypeDto>, ProblemHttpResult>> Update(Guid id, UpdateFormTypeRequest req, CommandDispatcher commands) =>
        (await commands.Send(new UpdateFormType(id, req.Title, req.FormJson, req.IsPublic, User))).ToHttpOrProblem(TypedResults.Ok);

    [HttpDelete("{id:guid}")]
    [EndpointName("DeleteFormType")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<NoContent, ProblemHttpResult>> Delete(Guid id, CommandDispatcher commands) =>
        (await commands.Send(new DeleteFormType(id, User))).ToHttpOrProblem(_ => TypedResults.NoContent());
}

[ApiController]
[Route("api/tenants/{tenant:guid}/form-types")]
[Tags("Form types")]
[AllowAnonymous]
[ProducesProblem(StatusCodes.Status404NotFound)]
public sealed class PublicFormTypesController : ControllerBase
{
    [HttpGet("options")]
    [EndpointName("ListPublicFormTypeOptions")]
    public async Task<Ok<List<TypeOptionDto>>> Options(CurrentTenant tenant, TenantDbContext db) =>
        TypedResults.Ok(await FormTypeQueries.Options(db.FormTypes.PublicIn(tenant.Id)).ToListAsync());
}

public static class FormTypeQueries
{
    public static IQueryable<TypeOptionDto> Options(IQueryable<FormType> types) =>
        types.OrderBy(x => x.Title).Select(x => new TypeOptionDto(x.Id, x.Title, x.IsPublic, x.TenantId));
}
