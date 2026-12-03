using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using QuestionnaireBuilder.Api.Data;

namespace QuestionnaireBuilder.Api.Api;

public static class QuestionnaireTypeEndpoints
{
    private const string Model = "QuestionnaireType";

    public static void MapQuestionnaireTypeEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/questionnaire-types");

        g.MapGet("", async (AppDbContext db) =>
            (await db.QuestionnaireTypes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(QuestionnaireTypeDto.From));

        g.MapPost("", async (JsonObject? body, AppDbContext db) =>
        {
            var f = new Fields(body);
            var title = f.Char("title", required: true);
            var json = f.Json("questionnaireJson");
            if (!f.IsValid) return f.BadRequest();

            var type = new QuestionnaireType { Title = title.Value!, QuestionnaireJson = json.IsSet ? json.Value : "{}" };
            db.Add(type);
            await db.SaveChangesAsync();
            return ApiResults.Created(QuestionnaireTypeDto.From(type));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.QuestionnaireTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? Results.Ok(QuestionnaireTypeDto.From(type))
                : ApiResults.NotFound(Model));

        g.MapPatch("{id:guid}", async (Guid id, JsonObject? body, AppDbContext db) =>
        {
            var type = await db.QuestionnaireTypes.FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(Model);

            var f = new Fields(body, partial: true);
            var title = f.Char("title", required: true);
            var json = f.Json("questionnaireJson");
            if (!f.IsValid) return f.BadRequest();

            if (title.IsSet) type.Title = title.Value!;
            if (json.IsSet) type.QuestionnaireJson = json.Value;
            // DRF saves (and bumps updated_at) even when nothing changed.
            db.Entry(type).State = EntityState.Modified;
            await db.SaveChangesAsync();
            return Results.Ok(QuestionnaireTypeDto.From(type));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.QuestionnaireTypes.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : Results.NoContent());
    }
}
