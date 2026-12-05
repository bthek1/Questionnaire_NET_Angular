using System.Text.Json;
using System.Text.Json.Nodes;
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

        g.MapGet("", async (AppDbContext db) =>
            (await db.BatteryTypes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(BatteryTypeDto.From))
            .WithName("ListBatteryTypes");

        g.MapPost("", async Task<Created<BatteryTypeDto>> (CreateBatteryTypeRequest req, AppDbContext db) =>
        {
            var type = new BatteryType
            {
                Title = req.Title!.Trim(),
                Description = RequestText.BlankToNull(req.Description),
                FormTypeIds = JsonSerializer.Serialize(req.FormTypeIds ?? []),
            };
            db.Add(type);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/battery-types/{type.Id}/", BatteryTypeDto.From(type));
        })
            .WithName("CreateBatteryType")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await db.BatteryTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? TypedResults.Ok(BatteryTypeDto.From(type))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> (Guid id, UpdateBatteryTypeRequest req, AppDbContext db) =>
        {
            var type = await db.BatteryTypes.FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(model);

            if (req.Title is not null) type.Title = req.Title.Trim();
            if (req.Description is not null) type.Description = RequestText.BlankToNull(req.Description);
            if (req.FormTypeIds is not null) type.FormTypeIds = JsonSerializer.Serialize(req.FormTypeIds);
            await db.SaveChangesAsync();
            return TypedResults.Ok(BatteryTypeDto.From(type));
        })
            .WithName("UpdateBatteryType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await db.BatteryTypes.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : TypedResults.NoContent())
            .WithName("DeleteBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    public static void MapBatteryEndpoints(this IEndpointRouteBuilder app)
    {
        const string model = "Battery";
        var g = app.MapGroup("/api/batteries").WithTags("Batteries");

        g.MapGet("", async (AppDbContext db) =>
            (await Full(db).OrderByDescending(x => x.CreatedAt).ToListAsync()).Select(BatteryDto.From))
            .WithName("ListBatteries");

        // Creates the battery plus one form per type id, in order, all or nothing.
        g.MapPost("", async Task<Results<Created<BatteryDto>, ValidationProblem>> (CreateBatteryRequest req, AppDbContext db) =>
        {
            var batteryType = await db.BatteryTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BatteryTypeId);
            if (batteryType is null)
                return ApiResults.Invalid("batteryTypeId", $"Battery type \"{req.BatteryTypeId}\" does not exist.");

            var (slotTypeIds, errors) = await ResolveSlotTypes(batteryType, db);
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

            return TypedResults.Created($"/api/batteries/{battery.Id}/", BatteryDto.From(await Full(db).SingleAsync(x => x.Id == battery.Id)));
        })
            .WithName("CreateBattery")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await Full(db).FirstOrDefaultAsync(x => x.Id == id) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await db.Batteries.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : TypedResults.NoContent())
            .WithName("DeleteBattery")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("by-token/{token:guid}", async Task<Results<Ok<BatteryDto>, ProblemHttpResult>> (Guid token, AppDbContext db) =>
            await Full(db).FirstOrDefaultAsync(x => x.ShareToken == token) is { } b
                ? TypedResults.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model))
            .WithName("GetBatteryByToken")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    // One SQL query: battery, its type, its slots and each slot's type.
    private static IQueryable<Battery> Full(AppDbContext db) =>
        db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Forms).ThenInclude(x => x.FormType);

    private static Guid? ParseGuid(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String && Guid.TryParse(v.GetValue<string>(), out var id)
            ? id
            : null;

    // The stored list can still name a form type that was deleted later, and rows
    // written before typed requests may hold anything. Check before inserting,
    // instead of failing on the foreign key mid-insert.
    private static async Task<(List<Guid> Ids, List<string> Errors)> ResolveSlotTypes(BatteryType type, AppDbContext db)
    {
        var errors = new List<string>();
        if (JsonNode.Parse(type.FormTypeIds) is not JsonArray array)
        {
            return ([], ["Battery type formTypeIds must be a list."]);
        }

        var ids = new List<Guid>();
        foreach (var item in array)
        {
            if (ParseGuid(item) is { } id) ids.Add(id);
            else errors.Add($"\"{item?.ToJsonString()}\" is not a valid UUID.");
        }

        var distinct = ids.Distinct().ToList();
        var existing = await db.FormTypes.Where(x => distinct.Contains(x.Id)).Select(x => x.Id).ToListAsync();
        foreach (var missing in distinct.Except(existing))
            errors.Add($"Form type \"{missing}\" does not exist.");
        return (ids, errors);
    }
}
