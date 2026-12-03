using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;
using FormBuilder.Api.Json;
using FormBuilder.Api.Pdf;

namespace FormBuilder.Api.Api;

public static class FormEndpoints
{
    private const string Model = "Form";

    public static void MapFormEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/forms");

        g.MapGet("", async (AppDbContext db) =>
            (await WithType(db).OrderByDescending(x => x.CreatedAt).ToListAsync()).Select(FormDto.From));

        g.MapPost("", async (JsonObject? body, AppDbContext db) =>
        {
            var f = new Fields(body);
            var typeId = f.Uuid("formTypeId", required: true);
            var name = f.Char("name", allowBlank: true);
            var answers = f.Json("answers");
            var metrics = f.Json("metrics");
            await CheckTypeExists(f, typeId, db);
            if (!f.IsValid) return f.BadRequest();

            var q = new Form
            {
                FormTypeId = typeId.Value,
                Name = name.Value ?? "",
                AnswersJson = answers.IsSet ? answers.Value : "{}",
                MetricsJson = metrics.IsSet ? metrics.Value : "{}",
            };
            db.Add(q);
            await db.SaveChangesAsync();
            return ApiResults.Created(FormDto.From(await WithType(db).SingleAsync(x => x.Id == q.Id)));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await WithType(db).FirstOrDefaultAsync(x => x.Id == id) is { } q
                ? Results.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model));

        g.MapPatch("{id:guid}", async (Guid id, JsonObject? body, AppDbContext db) =>
        {
            var q = await db.Forms.FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);

            var f = new Fields(body, partial: true);
            var typeId = f.Uuid("formTypeId", required: true);
            var name = f.Char("name", allowBlank: true);
            var answers = f.Json("answers");
            var metrics = f.Json("metrics");
            await CheckTypeExists(f, typeId, db);
            if (!f.IsValid) return f.BadRequest();

            if (typeId.IsSet) q.FormTypeId = typeId.Value;
            if (name.IsSet) q.Name = name.Value!;
            if (answers.IsSet) q.AnswersJson = answers.Value;
            if (metrics.IsSet) q.MetricsJson = metrics.Value;
            db.Entry(q).State = EntityState.Modified;
            await db.SaveChangesAsync();
            return Results.Ok(FormDto.From(await WithType(db).SingleAsync(x => x.Id == id)));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.Forms.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : Results.NoContent());

        g.MapGet("{id:guid}/pdf", async (Guid id, AppDbContext db) =>
        {
            var q = await WithType(db).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            byte[] pdf;
            try
            {
                pdf = ResponsePdf.Generate(q.FormType, q);
            }
            catch (InvalidOperationException e)
            {
                return Results.Text(e.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            return Results.File(pdf, "application/pdf", ResponsePdf.FileName(q.FormType.Title, DateTime.UtcNow));
        });

        g.MapGet("by-token/{token:guid}", async (Guid token, AppDbContext db) =>
            await WithType(db).FirstOrDefaultAsync(x => x.ShareToken == token) is { } q
                ? Results.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model));

        // Latest submitted answers for the same type, used to pre-fill repeat assessments.
        g.MapGet("by-token/{token:guid}/prior-answers", async (Guid token, AppDbContext db) =>
        {
            var current = await db.Forms.Where(x => x.ShareToken == token)
                .Select(x => new { x.Id, x.FormTypeId }).FirstOrDefaultAsync();
            if (current is null) return ApiResults.NotFound(Model);

            var prior = await db.Forms
                .Where(x => x.FormTypeId == current.FormTypeId && x.SubmittedAt != null && x.Id != current.Id)
                .OrderByDescending(x => x.SubmittedAt)
                .Select(x => x.AnswersJson)
                .FirstOrDefaultAsync();
            return Results.Ok(new { answers = ApiJson.Parse(prior ?? "{}") });
        });

        g.MapPatch("by-token/{token:guid}/submit", async (Guid token, JsonObject? body, AppDbContext db) =>
        {
            if (!await db.Forms.AnyAsync(x => x.ShareToken == token)) return ApiResults.NotFound(Model);

            var answers = body?["answers"]?.ToJsonString() ?? "{}";
            var metrics = body?["metrics"]?.ToJsonString() ?? "{}";
            var now = Clock.UtcNow();

            // One conditional UPDATE, so two concurrent submits cannot both win.
            // Raw SQL because EF 10 ExecuteUpdate cannot set a column from a navigation.
            var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE forms_form AS q
                SET answers_json = {answers}::jsonb,
                    metrics_json = {metrics}::jsonb,
                    form_json_snapshot = t.form_json,
                    submitted_at = {now},
                    updated_at = {now}
                FROM forms_formtype AS t
                WHERE t.id = q.form_type_id AND q.share_token = {token} AND q.submitted_at IS NULL
                """);
            if (updated == 0) return Results.Conflict(new { detail = "Already submitted." });

            return Results.Ok(FormDto.From(await WithType(db).SingleAsync(x => x.ShareToken == token)));
        });
    }

    private static IQueryable<Form> WithType(AppDbContext db) =>
        db.Forms.AsNoTracking().Include(x => x.FormType);

    private static async Task CheckTypeExists(Fields f, Opt<Guid> typeId, AppDbContext db)
    {
        if (typeId.IsSet && !await db.FormTypes.AnyAsync(x => x.Id == typeId.Value))
            f.Add("formTypeId", $"Invalid pk \"{typeId.Value}\" - object does not exist.");
    }
}
