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

        g.MapPost("", async (CreateFormRequest req, AppDbContext db) =>
        {
            if (await MissingType(req.FormTypeId, db) is { } problem) return problem;

            var q = new Form
            {
                FormTypeId = req.FormTypeId!.Value,
                Name = req.Name?.Trim() ?? "",
                AnswersJson = RequestText.Json(req.Answers, "{}"),
                MetricsJson = RequestText.Json(req.Metrics, "{}"),
            };
            db.Add(q);
            await db.SaveChangesAsync();
            return ApiResults.Created(FormDto.From(await WithType(db).SingleAsync(x => x.Id == q.Id)));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await WithType(db).FirstOrDefaultAsync(x => x.Id == id) is { } q
                ? Results.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model));

        g.MapPatch("{id:guid}", async (Guid id, UpdateFormRequest req, AppDbContext db) =>
        {
            var q = await db.Forms.FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            if (await MissingType(req.FormTypeId, db) is { } problem) return problem;

            q.FormTypeId = req.FormTypeId ?? q.FormTypeId;
            q.Name = req.Name?.Trim() ?? q.Name;
            q.AnswersJson = RequestText.Json(req.Answers, q.AnswersJson);
            q.MetricsJson = RequestText.Json(req.Metrics, q.MetricsJson);
            await db.SaveChangesAsync();
            return Results.Ok(FormDto.From(await WithType(db).SingleAsync(x => x.Id == id)));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.Forms.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : Results.NoContent());

        g.MapGet("{id:guid}/pdf", async (Guid id, AppDbContext db, TimeProvider time) =>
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
                return ApiResults.BadRequest(e.Message);
            }
            return Results.File(pdf, "application/pdf", ResponsePdf.FileName(q.FormType.Title, time.GetUtcNow().UtcDateTime));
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

        g.MapPatch("by-token/{token:guid}/submit", async (Guid token, SubmitFormRequest? req, AppDbContext db, TimeProvider time) =>
        {
            if (!await db.Forms.AnyAsync(x => x.ShareToken == token)) return ApiResults.NotFound(Model);

            var answers = RequestText.Json(req?.Answers, "{}");
            var metrics = RequestText.Json(req?.Metrics, "{}");
            var now = time.GetUtcNowMicros();

            // One conditional UPDATE, so two concurrent submits cannot both win.
            // Raw SQL because EF 10 ExecuteUpdate cannot set a column from a navigation.
            var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE forms AS q
                SET answers_json = {answers}::jsonb,
                    metrics_json = {metrics}::jsonb,
                    form_json_snapshot = t.form_json,
                    submitted_at = {now},
                    updated_at = {now}
                FROM form_types AS t
                WHERE t.id = q.form_type_id AND q.share_token = {token} AND q.submitted_at IS NULL
                """);
            if (updated == 0) return ApiResults.Conflict("This form was already submitted.");

            return Results.Ok(FormDto.From(await WithType(db).SingleAsync(x => x.ShareToken == token)));
        });
    }

    private static IQueryable<Form> WithType(AppDbContext db) =>
        db.Forms.AsNoTracking().Include(x => x.FormType);

    // Null passes: [Required] rejects it on POST, and on PATCH it means unchanged.
    private static async Task<IResult?> MissingType(Guid? typeId, AppDbContext db) =>
        typeId is { } id && !await db.FormTypes.AnyAsync(x => x.Id == id)
            ? TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["formTypeId"] = [$"Form type \"{id}\" does not exist."],
            })
            : null;
}
