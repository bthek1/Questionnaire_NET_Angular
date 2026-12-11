using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

public static class BatteryEndpoints
{
    public static void MapBatteryTypeEndpoints(this IEndpointRouteBuilder app)
    {
        const string model = "Battery type";
        var g = app.MapGroup("/api/battery-types").WithTags("Battery types");

        g.MapGet("", async (ClaimsPrincipal user, AppDbContext db) =>
            (await db.BatteryTypes.AsNoTracking().OwnedBy(user).OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(BatteryTypeDto.From))
            .WithName("ListBatteryTypes");

        g.MapPost("", async Task<Results<Created<BatteryTypeDto>, ValidationProblem>> (CreateBatteryTypeRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            if (await InvalidFormTypes(req.FormTypeIds, user, db) is { } problem) return problem;
            var type = new BatteryType
            {
                Title = req.Title!.Trim(),
                Description = RequestText.BlankToNull(req.Description),
                FormTypeIds = req.FormTypeIds ?? [],
                OwnerId = user.UserId(),
            };
            db.Add(type);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/battery-types/{type.Id}", BatteryTypeDto.From(type));
        })
            .WithName("CreateBatteryType")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
            await db.BatteryTypes.AsNoTracking().OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? TypedResults.Ok(BatteryTypeDto.From(type))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateBatteryTypeRequest req, ClaimsPrincipal user, AppDbContext db) =>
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

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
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

        g.MapGet("", async (ClaimsPrincipal user, AppDbContext db) =>
            (await Full(db).OwnedBy(user).OrderByDescending(x => x.CreatedAt).ToListAsync()).Select(BatteryDto.From))
            .WithName("ListBatteries");

        // Creates the battery plus one form per type id, in order, all or nothing.
        g.MapPost("", async Task<Results<Created<BatteryDto>, ValidationProblem>> (CreateBatteryRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            var batteryType = await db.BatteryTypes.AsNoTracking().OwnedBy(user).FirstOrDefaultAsync(x => x.Id == req.BatteryTypeId);
            if (batteryType is null)
                return ApiResults.Invalid("batteryTypeId", $"Battery type \"{req.BatteryTypeId}\" does not exist.");

            var slotTypeIds = batteryType.FormTypeIds;
            var errors = await MissingFormTypes(slotTypeIds, user, db);
            if (errors.Count > 0) return ApiResults.Invalid("formTypeIds", [.. errors]);

            await using var tx = await db.Database.BeginTransactionAsync();
            var battery = new Battery { BatteryTypeId = batteryType.Id, Name = req.Name?.Trim() ?? "" };
            db.Add(battery);
            for (var i = 0; i < slotTypeIds.Count; i++)
            {
                db.Add(new Form { FormTypeId = slotTypeIds[i], Battery = battery, BatteryOrder = i });
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            return TypedResults.Created($"/api/batteries/{battery.Id}", BatteryDto.From(await Full(db).SingleAsync(x => x.Id == battery.Id)));
        })
            .WithName("CreateBattery")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
            await Full(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
            await db.Batteries.OwnedBy(user).Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : TypedResults.NoContent())
            .WithName("DeleteBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, AppDbContext db) =>
            await Full(db).FirstOrDefaultAsync(x => x.ShareToken == token) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    // One SQL query: battery, its type, its slots and each slot's type.
    private static IQueryable<Battery> Full(AppDbContext db) =>
        db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Forms).ThenInclude(x => x.FormType);

    // A battery type may list only the caller's own form types.
    private static async Task<ValidationProblem?> InvalidFormTypes(List<Guid>? ids, ClaimsPrincipal user, AppDbContext db) =>
        ids is not null && await MissingFormTypes(ids, user, db) is { Count: > 0 } errors
            ? ApiResults.Invalid("formTypeIds", [.. errors])
            : null;

    // The stored list can name a form type that was deleted later. Check before
    // inserting, instead of failing on the foreign key mid-insert. Another owner's
    // type reads as missing.
    private static async Task<List<string>> MissingFormTypes(List<Guid> ids, ClaimsPrincipal user, AppDbContext db)
    {
        var distinct = ids.Distinct().ToList();
        var existing = await db.FormTypes.OwnedBy(user).Where(x => distinct.Contains(x.Id)).Select(x => x.Id).ToListAsync();
        return distinct.Except(existing).Select(missing => $"Form type \"{missing}\" does not exist.").ToList();
    }
}
