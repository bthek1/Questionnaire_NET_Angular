using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.BatteryTypes;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

// Dependencies are action parameters, not constructor ones: UseCurrentTenant answers 503 for an
// action that takes a TenantDbContext or the CommandDispatcher, before either is made.
[ApiController]
[Route("api/battery-types")]
[Tags("Battery types")]
[Consumes("application/json")]
public sealed class BatteryTypesController : ControllerBase
{
    private const string Model = "Battery type";

    [HttpGet]
    [EndpointName("ListBatteryTypes")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<BatteryTypeDto>>> List([FromQuery] TypeListQuery query, TenantDbContext db) =>
        TypedResults.Ok(await db.BatteryTypes.AsNoTracking().OwnedBy(User).Filter(query).Sort(query).ToPageAsync(query, BatteryTypeDto.From));

    // Every type to create from, for a dropdown, so it has no pages.
    [HttpGet("options")]
    [EndpointName("ListBatteryTypeOptions")]
    public async Task<Ok<List<TypeOptionDto>>> Options(TenantDbContext db) =>
        TypedResults.Ok(await BatteryTypeQueries.Options(db.BatteryTypes.OwnedBy(User), db).ToListAsync());

    [HttpPost]
    [EndpointName("CreateBatteryType")]
    public async Task<Results<Created<BatteryTypeDto>, ValidationProblem>> Create(CreateBatteryTypeRequest req, CommandDispatcher commands) =>
        (await commands.Send(new CreateBatteryType(req.Title!, req.Description, req.FormTypeIds, User)))
            .ToHttpOrInvalid(type => TypedResults.Created($"/api/battery-types/{type.Id}", type));

    [HttpGet("{id:guid}")]
    [EndpointName("GetBatteryType")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> Get(Guid id, TenantDbContext db) =>
        await db.BatteryTypes.AsNoTracking().OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id) is { } type
            ? TypedResults.Ok(BatteryTypeDto.From(type))
            : ApiResults.NotFound(Model);

    [HttpPatch("{id:guid}")]
    [EndpointName("UpdateBatteryType")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> Update(Guid id, UpdateBatteryTypeRequest req, CommandDispatcher commands) =>
        (await commands.Send(new UpdateBatteryType(id, req.Title, req.Description, req.FormTypeIds, User)))
            .ToHttp(TypedResults.Ok);

    [HttpDelete("{id:guid}")]
    [EndpointName("DeleteBatteryType")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<NoContent, ProblemHttpResult>> Delete(Guid id, CommandDispatcher commands) =>
        (await commands.Send(new DeleteBatteryType(id, User))).ToHttpOrProblem(_ => TypedResults.NoContent());
}

[ApiController]
[Route("api/tenants/{tenant:guid}/battery-types")]
[Tags("Battery types")]
[AllowAnonymous]
[ProducesProblem(StatusCodes.Status404NotFound)]
public sealed class PublicBatteryTypesController : ControllerBase
{
    [HttpGet("options")]
    [EndpointName("ListPublicBatteryTypeOptions")]
    public async Task<Ok<List<TypeOptionDto>>> Options(CurrentTenant tenant, TenantDbContext db) =>
        TypedResults.Ok(await BatteryTypeQueries.PublicOptions(tenant.Id, db).ToListAsync());
}

public static class BatteryTypeQueries
{
    // A battery type without forms is only offered to its owner.
    public static IQueryable<TypeOptionDto> PublicOptions(Guid tenant, TenantDbContext db) =>
        Options(db.BatteryTypes.PublicIn(tenant, db).Where(x => x.FormTypeIds.Count > 0), db);

    public static IQueryable<TypeOptionDto> Options(IQueryable<BatteryType> types, TenantDbContext db) =>
        types.OrderBy(x => x.Title)
            .Select(x => new TypeOptionDto(x.Id, x.Title, !db.FormTypes.Any(t => !t.IsPublic && x.FormTypeIds.Contains(t.Id)), x.TenantId));
}
