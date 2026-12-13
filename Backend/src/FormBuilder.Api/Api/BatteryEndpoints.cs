using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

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

        g.MapPost("", async Task<Results<Created<BatteryTypeDto>, ValidationProblem>> (CreateBatteryTypeRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            if (await InvalidFormTypes(req.FormTypeIds, user, db) is { } problem) return problem;
            var type = new BatteryType
            {
                Title = req.Title!.Trim(),
                Description = RequestText.BlankToNull(req.Description),
                FormTypeIds = req.FormTypeIds ?? [],
                TenantId = user.TenantId(),
            };
            db.Add(type);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/battery-types/{type.Id}", BatteryTypeDto.From(type));
        })
            .WithName("CreateBatteryType")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.BatteryTypes.AsNoTracking().OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? TypedResults.Ok(BatteryTypeDto.From(type))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateBatteryTypeRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var type = await db.BatteryTypes.OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(model);
            if (await InvalidFormTypes(req.FormTypeIds, user, db) is { } problem) return problem;

            if (req.Title is not null) type.Title = req.Title.Trim();
            if (req.Description is not null) type.Description = RequestText.BlankToNull(req.Description);
            if (req.FormTypeIds is not null) type.FormTypeIds = req.FormTypeIds;
            await db.SaveChangesAsync();
            return TypedResults.Ok(BatteryTypeDto.From(type));
        })
            .WithName("UpdateBatteryType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.BatteryTypes.OwnedBy(user).Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : TypedResults.NoContent())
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

        g.MapPost("", (CreateBatteryRequest req, ClaimsPrincipal user, TenantDbContext db) =>
            CreateAsync(req, db.BatteryTypes.OwnedBy(user), byVisitor: false, db))
            .WithName("CreateBattery")
            .ProducesValidationProblem();

        // Anyone may use a battery type whose form types are all public.
        open.MapPost("", (CreateBatteryRequest req, CurrentTenant tenant, TenantDbContext db) =>
            CreateAsync(req, db.BatteryTypes.PublicIn(tenant.Id, db), byVisitor: true, db))
            .WithName("CreatePublicBattery")
            .AllowAnonymous()
            .RequireRateLimiting(AuthSetup.VisitorWritePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await Full(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.Batteries.OwnedBy(user).Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : TypedResults.NoContent())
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
        open.MapPatch("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, RenameRequest req, CurrentTenant tenant, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var b = await db.Batteries.Include(x => x.BatteryType).Include(x => x.Forms).ThenInclude(x => x.FormType).ReachableIn(tenant.Id, user)
                .FirstOrDefaultAsync(x => x.ShareToken == token && x.Forms.Any(f => f.CreatedByVisitor));
            if (b is null) return ApiResults.NotFound(model);
            if (b.Forms.All(f => f.SubmittedAt is not null)) return ApiResults.Conflict("This battery is already complete.");

            b.Name = req.Name?.Trim() ?? b.Name;
            await db.SaveChangesAsync();
            return TypedResults.Ok(BatteryDto.From(b));
        })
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

    // Creates the battery plus one form per type id, in order, all or nothing.
    private static async Task<Results<Created<BatteryDto>, ValidationProblem>> CreateAsync(
        CreateBatteryRequest req, IQueryable<BatteryType> allowed, bool byVisitor, TenantDbContext db)
    {
        var batteryType = await allowed.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BatteryTypeId);
        if (batteryType is null)
            return ApiResults.Invalid("batteryTypeId", $"Battery type \"{req.BatteryTypeId}\" does not exist.");

        var slotTypeIds = batteryType.FormTypeIds;
        if (byVisitor && slotTypeIds.Count == 0)
            return ApiResults.Invalid("batteryTypeId", "This battery type has no forms yet.");
        var errors = await MissingFormTypes(slotTypeIds, db.FormTypes.Where(x => x.TenantId == batteryType.TenantId));
        if (errors.Count > 0) return ApiResults.Invalid("formTypeIds", [.. errors]);

        await using var tx = await db.Database.BeginTransactionAsync();
        var battery = new Battery { BatteryTypeId = batteryType.Id, Name = req.Name?.Trim() ?? "" };
        db.Add(battery);
        for (var i = 0; i < slotTypeIds.Count; i++)
        {
            db.Add(new Form { FormTypeId = slotTypeIds[i], Battery = battery, BatteryOrder = i, CreatedByVisitor = byVisitor });
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return TypedResults.Created($"/api/batteries/{battery.Id}", BatteryDto.From(await Full(db).SingleAsync(x => x.Id == battery.Id)));
    }

    // One SQL query: battery, its type, its slots and each slot's type.
    private static IQueryable<Battery> Full(TenantDbContext db) =>
        db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Forms).ThenInclude(x => x.FormType);

    // A battery type may list only the caller's own form types.
    private static async Task<ValidationProblem?> InvalidFormTypes(List<Guid>? ids, ClaimsPrincipal user, TenantDbContext db) =>
        ids is not null && await MissingFormTypes(ids, db.FormTypes.OwnedBy(user)) is { Count: > 0 } errors
            ? ApiResults.Invalid("formTypeIds", [.. errors])
            : null;

    // The stored list can name a form type that was deleted later. Check before
    // inserting, instead of failing on the foreign key mid-insert. Another owner's
    // type reads as missing.
    private static async Task<List<string>> MissingFormTypes(List<Guid> ids, IQueryable<FormType> allowed)
    {
        var distinct = ids.Distinct().ToList();
        var existing = await allowed.Where(x => distinct.Contains(x.Id)).Select(x => x.Id).ToListAsync();
        return distinct.Except(existing).Select(missing => $"Form type \"{missing}\" does not exist.").ToList();
    }
}
