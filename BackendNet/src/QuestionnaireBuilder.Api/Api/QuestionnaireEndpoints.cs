using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using QuestionnaireBuilder.Api.Data;
using QuestionnaireBuilder.Api.Json;
using QuestionnaireBuilder.Api.Pdf;

namespace QuestionnaireBuilder.Api.Api;

public static class QuestionnaireEndpoints
{
    private const string Model = "Questionnaire";

    public static void MapQuestionnaireEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/questionnaires");

        g.MapGet("", async (AppDbContext db) =>
            (await WithType(db).OrderByDescending(x => x.CreatedAt).ToListAsync()).Select(QuestionnaireDto.From));

        g.MapPost("", async (JsonObject? body, AppDbContext db) =>
        {
            var f = new Fields(body);
            var typeId = f.Uuid("questionnaireTypeId", required: true);
            var name = f.Char("name", allowBlank: true);
            var answers = f.Json("answers");
            var metrics = f.Json("metrics");
            await CheckTypeExists(f, typeId, db);
            if (!f.IsValid) return f.BadRequest();

            var q = new Questionnaire
            {
                QuestionnaireTypeId = typeId.Value,
                Name = name.Value ?? "",
                AnswersJson = answers.IsSet ? answers.Value : "{}",
                MetricsJson = metrics.IsSet ? metrics.Value : "{}",
            };
            db.Add(q);
            await db.SaveChangesAsync();
            return ApiResults.Created(QuestionnaireDto.From(await WithType(db).SingleAsync(x => x.Id == q.Id)));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await WithType(db).FirstOrDefaultAsync(x => x.Id == id) is { } q
                ? Results.Ok(QuestionnaireDto.From(q))
                : ApiResults.NotFound(Model));

        g.MapPatch("{id:guid}", async (Guid id, JsonObject? body, AppDbContext db) =>
        {
            var q = await db.Questionnaires.FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);

            var f = new Fields(body, partial: true);
            var typeId = f.Uuid("questionnaireTypeId", required: true);
            var name = f.Char("name", allowBlank: true);
            var answers = f.Json("answers");
            var metrics = f.Json("metrics");
            await CheckTypeExists(f, typeId, db);
            if (!f.IsValid) return f.BadRequest();

            if (typeId.IsSet) q.QuestionnaireTypeId = typeId.Value;
            if (name.IsSet) q.Name = name.Value!;
            if (answers.IsSet) q.AnswersJson = answers.Value;
            if (metrics.IsSet) q.MetricsJson = metrics.Value;
            db.Entry(q).State = EntityState.Modified;
            await db.SaveChangesAsync();
            return Results.Ok(QuestionnaireDto.From(await WithType(db).SingleAsync(x => x.Id == id)));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.Questionnaires.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : Results.NoContent());

        g.MapGet("{id:guid}/pdf", async (Guid id, AppDbContext db) =>
        {
            var q = await WithType(db).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            byte[] pdf;
            try
            {
                pdf = ResponsePdf.Generate(q.QuestionnaireType, q);
            }
            catch (InvalidOperationException e)
            {
                return Results.Text(e.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.File(pdf, "application/pdf", ResponsePdf.FileName(q.QuestionnaireType.Title, DateTime.UtcNow));
        });

        g.MapGet("by-token/{token:guid}", async (Guid token, AppDbContext db) =>
            await WithType(db).FirstOrDefaultAsync(x => x.ShareToken == token) is { } q
                ? Results.Ok(QuestionnaireDto.From(q))
                : ApiResults.NotFound(Model));

        // Latest submitted answers for the same type, used to pre-fill repeat assessments.
        g.MapGet("by-token/{token:guid}/prior-answers", async (Guid token, AppDbContext db) =>
        {
            var current = await db.Questionnaires.Where(x => x.ShareToken == token)
                .Select(x => new { x.Id, x.QuestionnaireTypeId }).FirstOrDefaultAsync();
            if (current is null) return ApiResults.NotFound(Model);

            var prior = await db.Questionnaires
                .Where(x => x.QuestionnaireTypeId == current.QuestionnaireTypeId && x.SubmittedAt != null && x.Id != current.Id)
                .OrderByDescending(x => x.SubmittedAt)
                .Select(x => x.AnswersJson)
                .FirstOrDefaultAsync();
            return Results.Ok(new { answers = ApiJson.Parse(prior ?? "{}") });
        });

        g.MapPatch("by-token/{token:guid}/submit", async (Guid token, JsonObject? body, AppDbContext db) =>
        {
            if (!await db.Questionnaires.AnyAsync(x => x.ShareToken == token)) return ApiResults.NotFound(Model);

            var answers = body?["answers"]?.ToJsonString() ?? "{}";
            var metrics = body?["metrics"]?.ToJsonString() ?? "{}";
            var now = Clock.UtcNow();

            // One conditional UPDATE, so two concurrent submits cannot both win.
            // Raw SQL because EF 10 ExecuteUpdate cannot set a column from a navigation.
            var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE questionnaires_questionnaire AS q
                SET answers_json = {answers}::jsonb,
                    metrics_json = {metrics}::jsonb,
                    questionnaire_json_snapshot = t.questionnaire_json,
                    submitted_at = {now},
                    updated_at = {now}
                FROM questionnaires_questionnairetype AS t
                WHERE t.id = q.questionnaire_type_id AND q.share_token = {token} AND q.submitted_at IS NULL
                """);
            if (updated == 0) return Results.Conflict(new { detail = "Already submitted." });

            return Results.Ok(QuestionnaireDto.From(await WithType(db).SingleAsync(x => x.ShareToken == token)));
        });
    }

    private static IQueryable<Questionnaire> WithType(AppDbContext db) =>
        db.Questionnaires.AsNoTracking().Include(x => x.QuestionnaireType);

    private static async Task CheckTypeExists(Fields f, Opt<Guid> typeId, AppDbContext db)
    {
        if (typeId.IsSet && !await db.QuestionnaireTypes.AnyAsync(x => x.Id == typeId.Value))
            f.Add("questionnaireTypeId", $"Invalid pk \"{typeId.Value}\" - object does not exist.");
    }
}
