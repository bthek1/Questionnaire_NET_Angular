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

        // Every type the caller may create from, for a dropdown, so it has no pages. "mine" is
        // for the owner pages: own types only, and a 401 that sends an owner whose session
        // ended to login. Without it, the public types of other tenants are included.
        // A battery type without forms is only offered to its owner.
        g.MapGet("options", async Task<Results<Ok<List<TypeOptionDto>>, ProblemHttpResult>> (ClaimsPrincipal user, TenantDbContext db, bool mine = false) =>
            mine && user.IsVisitor()
                ? ApiResults.SignInRequired()
                : TypedResults.Ok(await (mine ? db.BatteryTypes.OwnedBy(user) : db.BatteryTypes.UsableBy(user, db))
                    .Where(x => mine || x.FormTypeIds.Count > 0).OrderBy(x => x.Title)
                    .Select(x => new TypeOptionDto(x.Id, x.Title, !db.FormTypes.Any(t => !t.IsPublic && x.FormTypeIds.Contains(t.Id)))).ToListAsync()))
            .WithName("ListBatteryTypeOptions")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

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

        // Like GET /api/forms: a visitor gets every owner's batteries that hold no private form,
        // without share tokens.
        g.MapGet("", async ([AsParameters] BatteryListQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await Full(db).VisibleTo(user).Filter(query).Sort(query)
                .ToPageAsync(query, user.IsVisitor() ? BatteryDto.ForVisitor : (Func<Battery, BatteryDto>)BatteryDto.From))
            .WithName("ListBatteries")
            .AllowAnonymous()
            .ProducesValidationProblem();

        // Creates the battery plus one form per type id, in order, all or nothing. Anyone
        // may use a battery type whose form types are all public.
        g.MapPost("", async Task<Results<Created<BatteryDto>, ValidationProblem>> (CreateBatteryRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var batteryType = await db.BatteryTypes.AsNoTracking().UsableBy(user, db).FirstOrDefaultAsync(x => x.Id == req.BatteryTypeId);
            if (batteryType is null)
                return ApiResults.Invalid("batteryTypeId", $"Battery type \"{req.BatteryTypeId}\" does not exist.");

            var slotTypeIds = batteryType.FormTypeIds;
            var byOwner = batteryType.IsOwnedBy(user);
            if (!byOwner && slotTypeIds.Count == 0)
                return ApiResults.Invalid("batteryTypeId", "This battery type has no forms yet.");
            var errors = await MissingFormTypes(slotTypeIds, db.FormTypes.Where(x => x.TenantId == batteryType.TenantId));
            if (errors.Count > 0) return ApiResults.Invalid("formTypeIds", [.. errors]);

            await using var tx = await db.Database.BeginTransactionAsync();
            var battery = new Battery { BatteryTypeId = batteryType.Id, Name = req.Name?.Trim() ?? "" };
            db.Add(battery);
            for (var i = 0; i < slotTypeIds.Count; i++)
            {
                db.Add(new Form { FormTypeId = slotTypeIds[i], Battery = battery, BatteryOrder = i, CreatedByVisitor = !byOwner });
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            return TypedResults.Created($"/api/batteries/{battery.Id}", BatteryDto.From(await Full(db).SingleAsync(x => x.Id == battery.Id)));
        })
            .WithName("CreateBattery")
            .AllowAnonymous()
            .RequireRateLimiting(AuthSetup.VisitorWritePolicy)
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

        g.MapGet("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, ClaimsPrincipal user, TenantDbContext db) =>
            await Full(db).ReachableBy(user).FirstOrDefaultAsync(x => x.ShareToken == token) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // As RenameFormByToken: only a battery that someone outside the tenant created.
        g.MapPatch("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, RenameRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var b = await db.Batteries.Include(x => x.BatteryType).Include(x => x.Forms).ThenInclude(x => x.FormType).ReachableBy(user)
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
