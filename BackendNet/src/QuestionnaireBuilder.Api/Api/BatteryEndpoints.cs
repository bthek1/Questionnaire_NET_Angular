using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using QuestionnaireBuilder.Api.Data;

namespace QuestionnaireBuilder.Api.Api;

public static class BatteryEndpoints
{
    public static void MapBatteryTypeEndpoints(this IEndpointRouteBuilder app)
    {
        const string model = "BatteryType";
        var g = app.MapGroup("/api/battery-types");

        g.MapGet("", async (AppDbContext db) =>
            (await db.BatteryTypes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(BatteryTypeDto.From));

        g.MapPost("", async (JsonObject? body, AppDbContext db) =>
        {
            var f = new Fields(body);
            var title = f.Char("title", required: true);
            var description = f.Char("description", allowBlank: true, allowNull: true, maxLength: int.MaxValue);
            var ids = f.Json("questionnaireTypeIds");
            if (!f.IsValid) return f.BadRequest();

            var type = new BatteryType
            {
                Title = title.Value!,
                Description = description.Value,
                QuestionnaireTypeIds = ids.IsSet ? ids.Value : "[]",
            };
            db.Add(type);
            await db.SaveChangesAsync();
            return ApiResults.Created(BatteryTypeDto.From(type));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.BatteryTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? Results.Ok(BatteryTypeDto.From(type))
                : ApiResults.NotFound(model));

        g.MapPatch("{id:guid}", async (Guid id, JsonObject? body, AppDbContext db) =>
        {
            var type = await db.BatteryTypes.FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(model);

            var f = new Fields(body, partial: true);
            var title = f.Char("title", required: true);
            var description = f.Char("description", allowBlank: true, allowNull: true, maxLength: int.MaxValue);
            var ids = f.Json("questionnaireTypeIds");
            if (!f.IsValid) return f.BadRequest();

            if (title.IsSet) type.Title = title.Value!;
            if (description.IsSet) type.Description = description.Value;
            if (ids.IsSet) type.QuestionnaireTypeIds = ids.Value;
            db.Entry(type).State = EntityState.Modified;
            await db.SaveChangesAsync();
            return Results.Ok(BatteryTypeDto.From(type));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.BatteryTypes.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : Results.NoContent());
    }

    public static void MapBatteryEndpoints(this IEndpointRouteBuilder app)
    {
        const string model = "Battery";
        var g = app.MapGroup("/api/batteries");

        g.MapGet("", async (AppDbContext db) =>
            (await Full(db).OrderByDescending(x => x.CreatedAt).ToListAsync()).Select(BatteryDto.From));

        // Creates the battery plus one questionnaire per type id, in order, all or nothing.
        g.MapPost("", async (JsonObject? body, AppDbContext db) =>
        {
            // The frontend sends battery_type; batteryType is accepted too, as in Django.
            var typeId = ParseGuid(body?["battery_type"]) ?? ParseGuid(body?["batteryType"]);
            var batteryType = typeId is null ? null
                : await db.BatteryTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == typeId);
            if (batteryType is null) return ApiResults.NotFound("BatteryType");

            var f = new Fields(body);
            var name = f.Char("name", allowBlank: true, allowNull: true);
            var slotTypeIds = await ResolveSlotTypes(batteryType, f, db);
            if (!f.IsValid) return f.BadRequest();

            await using var tx = await db.Database.BeginTransactionAsync();
            var battery = new Battery { BatteryTypeId = batteryType.Id, Name = name.Value ?? "" };
            db.Add(battery);
            for (var i = 0; i < slotTypeIds.Count; i++)
            {
                db.Add(new Questionnaire { QuestionnaireTypeId = slotTypeIds[i], Battery = battery, BatteryOrder = i });
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();

            return ApiResults.Created(BatteryDto.From(await Full(db).SingleAsync(x => x.Id == battery.Id)));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await Full(db).FirstOrDefaultAsync(x => x.Id == id) is { } b
                ? Results.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model));

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.Batteries.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(model)
                : Results.NoContent());

        g.MapGet("by-token/{token:guid}", async (Guid token, AppDbContext db) =>
            await Full(db).FirstOrDefaultAsync(x => x.ShareToken == token) is { } b
                ? Results.Ok(BatteryDto.From(b))
                : ApiResults.NotFound(model));
    }

    // One SQL query: battery, its type, its slots and each slot's type.
    private static IQueryable<Battery> Full(AppDbContext db) =>
        db.Batteries.AsNoTracking()
            .Include(x => x.BatteryType)
            .Include(x => x.Questionnaires).ThenInclude(x => x.QuestionnaireType);

    private static Guid? ParseGuid(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String && Guid.TryParse(v.GetValue<string>(), out var id)
            ? id
            : null;

    // questionnaire_type_ids is free-form JSON. Reject anything that is not a list
    // of existing type ids, instead of failing on the foreign key mid-insert.
    private static async Task<List<Guid>> ResolveSlotTypes(BatteryType type, Fields f, AppDbContext db)
    {
        const string key = "questionnaireTypeIds";
        if (JsonNode.Parse(type.QuestionnaireTypeIds) is not JsonArray array)
        {
            f.Add(key, "Battery type questionnaireTypeIds must be a list.");
            return [];
        }

        var ids = new List<Guid>();
        foreach (var item in array)
        {
            if (ParseGuid(item) is { } id) ids.Add(id);
            else f.Add(key, $"\"{item?.ToJsonString()}\" is not a valid UUID.");
        }

        var distinct = ids.Distinct().ToList();
        var existing = await db.QuestionnaireTypes.Where(x => distinct.Contains(x.Id)).Select(x => x.Id).ToListAsync();
        foreach (var missing in distinct.Except(existing))
            f.Add(key, $"Questionnaire type \"{missing}\" does not exist.");
        return ids;
    }
}
