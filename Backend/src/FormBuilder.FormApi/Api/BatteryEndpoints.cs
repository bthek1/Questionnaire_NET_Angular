using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Commands;
using FormBuilder.FormApi.Commands.Batteries;
using FormBuilder.FormApi.Commands.BatteryTypes;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi.Api;

public static class BatteryEndpoints
{
    public static void MapBatteryTypeEndpoints(this IEndpointRouteBuilder app)
    {
        const string model = "Battery type";
        var g = app.MapGroup("/api/battery-types").WithTags("Battery types");

        g.MapGet("", async ([AsParameters] TypeListQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await db.BatteryTypes.AsNoTracking().OwnedBy(user).Filter(query).Sort(query).ToPageAsync(query, BatteryTypeDto.From))
            .WithName("ListBatteryTypes")
            .ProducesValidationProblem();

        // Every type to create from, for a dropdown, so it has no pages.
        g.MapGet("options", async (ClaimsPrincipal user, TenantDbContext db) =>
            await Options(db.BatteryTypes.OwnedBy(user), db).ToListAsync())
            .WithName("ListBatteryTypeOptions");

        app.MapTenantGroup("/battery-types").WithTags("Battery types").MapGet("options", async (CurrentTenant tenant, TenantDbContext db) =>
            await PublicOptions(tenant.Id, db).ToListAsync())
            .WithName("ListPublicBatteryTypeOptions")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPost("", async Task<Results<Created<BatteryTypeDto>, ValidationProblem>> (CreateBatteryTypeRequest req, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new CreateBatteryType(req.Title!, req.Description, req.FormTypeIds, user)))
                .ToHttpOrInvalid(type => TypedResults.Created($"/api/battery-types/{type.Id}", type)))
            .WithName("CreateBatteryType")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.BatteryTypes.AsNoTracking().OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? TypedResults.Ok(BatteryTypeDto.From(type))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateBatteryTypeRequest req, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new UpdateBatteryType(id, req.Title, req.Description, req.FormTypeIds, user)))
                .ToHttp(TypedResults.Ok))
            .WithName("UpdateBatteryType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new DeleteBatteryType(id, user))).ToHttpOrProblem(_ => TypedResults.NoContent()))
            .WithName("DeleteBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    public static void MapBatteryEndpoints(this IEndpointRouteBuilder app)
    {
        const string model = "Battery";
        var g = app.MapGroup("/api/batteries").WithTags("Batteries");

        var open = app.MapTenantGroup("/batteries").WithTags("Batteries");

        g.MapGet("", async ([AsParameters] BatteryListQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await Full(db).OwnedBy(user).Filter(query).Sort(query).ToPageAsync(query, BatteryDto.From))
            .WithName("ListBatteries")
            .ProducesValidationProblem();

        // Like the public list of forms, without any share tokens.
        open.MapGet("", async ([AsParameters] BatteryListQuery query, CurrentTenant tenant, TenantDbContext db) =>
            await Full(db).PublicIn(tenant.Id).Filter(query).Sort(query).ToPageAsync(query, BatteryDto.ForVisitor))
            .WithName("ListPublicBatteries")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPost("", async Task<Results<Created<BatteryDto>, ValidationProblem>> (CreateBatteryRequest req, ClaimsPrincipal user, CommandDispatcher commands) =>
            Created(await commands.Send(new CreateBattery(req.BatteryTypeId!.Value, req.Name, new Creator.Owner(user)))))
            .WithName("CreateBattery")
            .ProducesValidationProblem();

        // Anyone may use a battery type whose form types are all public.
        open.MapPost("", async Task<Results<Created<BatteryDto>, ValidationProblem>> (CreateBatteryRequest req, CurrentTenant tenant, CommandDispatcher commands) =>
            Created(await commands.Send(new CreateBattery(req.BatteryTypeId!.Value, req.Name, new Creator.Visitor(tenant.Id)))))
            .WithName("CreatePublicBattery")
            .AllowAnonymous()
            .RequireRateLimiting(VisitorLimits.WritePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await Full(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new DeleteBattery(id, user))).ToHttpOrProblem(_ => TypedResults.NoContent()))
            .WithName("DeleteBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        open.MapGet("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db) =>
            await Full(db).ReachableIn(tenant.Id, user).FirstOrDefaultAsync(x => x.ShareToken == token) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // As RenameFormByToken: only a battery that a visitor created.
        open.MapPatch("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, RenameRequest req, CurrentTenant tenant, ClaimsPrincipal user, CommandDispatcher commands) =>
            (await commands.Send(new RenameBatteryByToken(token, req.Name, tenant.Id, user))).ToHttpOrProblem(TypedResults.Ok))
            .WithName("RenameBatteryByToken")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    // A battery type without forms is only offered to its owner.
    public static IQueryable<TypeOptionDto> PublicOptions(Guid tenant, TenantDbContext db) =>
        Options(db.BatteryTypes.PublicIn(tenant, db).Where(x => x.FormTypeIds.Count > 0), db);

    private static IQueryable<TypeOptionDto> Options(IQueryable<BatteryType> types, TenantDbContext db) =>
        types.OrderBy(x => x.Title)
            .Select(x => new TypeOptionDto(x.Id, x.Title, !db.FormTypes.Any(t => !t.IsPublic && x.FormTypeIds.Contains(t.Id)), x.TenantId));

    private static Results<Created<BatteryDto>, ValidationProblem> Created(CommandResult<BatteryDto> result) =>
        result.ToHttpOrInvalid(b => TypedResults.Created($"/api/batteries/{b.Id}", b));

    // One SQL query: battery, its type, its slots and each slot's type.
    private static IQueryable<Battery> Full(TenantDbContext db) =>
        db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Forms).ThenInclude(x => x.FormType);
}
