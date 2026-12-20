using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.Batteries;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

[ApiController]
[Route("api/batteries")]
[Tags("Batteries")]
[Consumes("application/json")]
public sealed class BatteriesController : ControllerBase
{
    [HttpGet]
    [EndpointName("ListBatteries")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<BatteryDto>>> List([FromQuery] BatteryListQuery query, TenantDbContext db) =>
        TypedResults.Ok(await BatteryQueries.Full(db).OwnedBy(User).Filter(query).Sort(query).ToPageAsync(query, BatteryDto.From));

    [HttpPost]
    [EndpointName("CreateBattery")]
    public async Task<Results<Created<BatteryDto>, ValidationProblem>> Create(CreateBatteryRequest req, CommandDispatcher commands) =>
        BatteryQueries.Created(await commands.Send(new CreateBattery(req.BatteryTypeId!.Value, req.Name, new Creator.Owner(User))));

    [HttpGet("{id:guid}")]
    [EndpointName("GetBattery")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> Get(Guid id, TenantDbContext db) =>
        await BatteryQueries.Full(db).OwnedBy(User).FirstOrDefaultAsync(x => x.Id == id) is { } b
            ? TypedResults.Ok(BatteryDto.From(b))
            : ApiResults.NotFound(BatteryQueries.Model);

    [HttpDelete("{id:guid}")]
    [EndpointName("DeleteBattery")]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<Results<NoContent, ProblemHttpResult>> Delete(Guid id, CommandDispatcher commands) =>
        (await commands.Send(new DeleteBattery(id, User))).ToHttpOrProblem(_ => TypedResults.NoContent());
}

[ApiController]
[Route("api/tenants/{tenant:guid}/batteries")]
[Tags("Batteries")]
[Consumes("application/json")]
[AllowAnonymous]
[ProducesProblem(StatusCodes.Status404NotFound)]
public sealed class PublicBatteriesController : ControllerBase
{
    // Like the public list of forms, without any share tokens.
    [HttpGet]
    [EndpointName("ListPublicBatteries")]
    [ProducesValidationProblem]
    public async Task<Ok<PagedDto<BatteryDto>>> List([FromQuery] BatteryListQuery query, CurrentTenant tenant, TenantDbContext db) =>
        TypedResults.Ok(await BatteryQueries.Full(db).PublicIn(tenant.Id).Filter(query).Sort(query).ToPageAsync(query, BatteryDto.ForVisitor));

    // Anyone may use a battery type whose form types are all public.
    [HttpPost]
    [EndpointName("CreatePublicBattery")]
    [EnableRateLimiting(VisitorLimits.WritePolicy)]
    [ProducesProblem(StatusCodes.Status429TooManyRequests)]
    public async Task<Results<Created<BatteryDto>, ValidationProblem>> Create(CreateBatteryRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
        BatteryQueries.Created(await commands.Send(new CreateBattery(req.BatteryTypeId!.Value, req.Name, new Creator.Visitor(tenant.Id))));

    [HttpGet("by-token/{token:guid}")]
    [EndpointName("GetBatteryByToken")]
    public async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> GetByToken(Guid token, CurrentTenant tenant, TenantDbContext db) =>
        await BatteryQueries.Full(db).ReachableIn(tenant.Id, User).FirstOrDefaultAsync(x => x.ShareToken == token) is { } b
            ? TypedResults.Ok(BatteryDto.From(b))
            : ApiResults.NotFound(BatteryQueries.Model);

    // As RenameFormByToken: only a battery that a visitor created.
    [HttpPatch("by-token/{token:guid}")]
    [EndpointName("RenameBatteryByToken")]
    [ProducesValidationProblem]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> Rename(Guid token, RenameRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
        (await commands.Send(new RenameBatteryByToken(token, req.Name, tenant.Id, User))).ToHttpOrProblem(TypedResults.Ok);
}

public static class BatteryQueries
{
    public const string Model = "Battery";

    public static Results<Created<BatteryDto>, ValidationProblem> Created(CommandResult<BatteryDto> result) =>
        result.ToHttpOrInvalid(b => TypedResults.Created($"/api/batteries/{b.Id}", b));

    // One SQL query: battery, its type, its slots and each slot's type.
    public static IQueryable<Battery> Full(TenantDbContext db) =>
        db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Forms).ThenInclude(x => x.FormType);
}
