using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

public static class FormTypeEndpoints
{
    private const string Model = "FormType";

    public static void MapFormTypeEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/form-types");

        g.MapGet("", async (AppDbContext db) =>
            (await db.FormTypes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(FormTypeDto.From));

        g.MapPost("", async (JsonObject? body, AppDbContext db) =>
        {
            var f = new Fields(body);
            var title = f.Char("title", required: true);
            var json = f.Json("formJson");
            if (!f.IsValid) return f.BadRequest();

            var type = new FormType { Title = title.Value!, FormJson = json.IsSet ? json.Value : "{}" };
            db.Add(type);
            await db.SaveChangesAsync();
            return ApiResults.Created(FormTypeDto.From(type));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.FormTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? Results.Ok(FormTypeDto.From(type))
                : ApiResults.NotFound(Model));

        g.MapPatch("{id:guid}", async (Guid id, JsonObject? body, AppDbContext db) =>
        {
            var type = await db.FormTypes.FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(Model);

            var f = new Fields(body, partial: true);
            var title = f.Char("title", required: true);
            var json = f.Json("formJson");
            if (!f.IsValid) return f.BadRequest();

            if (title.IsSet) type.Title = title.Value!;
            if (json.IsSet) type.FormJson = json.Value;
            // DRF saves (and bumps updated_at) even when nothing changed.
            db.Entry(type).State = EntityState.Modified;
            await db.SaveChangesAsync();
            return Results.Ok(FormTypeDto.From(type));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.FormTypes.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : Results.NoContent());
    }
}
