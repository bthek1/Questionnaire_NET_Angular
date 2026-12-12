using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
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
        var g = app.MapGroup("/api/forms").WithTags("Forms");

        g.MapGet("", async (ClaimsPrincipal user, AppDbContext db) =>
            (await WithType(db).OwnedBy(user).OrderByDescending(x => x.CreatedAt).ToListAsync()).Select(FormDto.From))
            .WithName("ListForms");

        g.MapPost("", async Task<Results<Created<FormDto>, ValidationProblem>> (CreateFormRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            if (await MissingType(req.FormTypeId, user, db) is { } problem) return problem;

            var q = new Form
            {
                FormTypeId = req.FormTypeId!.Value,
                Name = req.Name?.Trim() ?? "",
                AnswersJson = RequestText.Json(req.Answers, "{}"),
                MetricsJson = RequestText.Json(req.Metrics, "{}"),
                IsPublic = req.IsPublic ?? false,
            };
            db.Add(q);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/forms/{q.Id}", FormDto.From(await WithType(db).SingleAsync(x => x.Id == q.Id)));
        })
            .WithName("CreateForm")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
            await WithType(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } q
                ? TypedResults.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model))
            .WithName("GetForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateFormRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            var q = await db.Forms.OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            if (await MissingType(req.FormTypeId, user, db) is { } problem) return problem;

            if (req.IsPublic is true && !q.CanBePublic)
                return ApiResults.Invalid("isPublic", "A battery form or a public response cannot be listed publicly.");

            q.FormTypeId = req.FormTypeId ?? q.FormTypeId;
            q.Name = req.Name?.Trim() ?? q.Name;
            q.AnswersJson = RequestText.Json(req.Answers, q.AnswersJson);
            q.MetricsJson = RequestText.Json(req.Metrics, q.MetricsJson);
            q.IsPublic = req.IsPublic ?? q.IsPublic;
            await db.SaveChangesAsync();
            return TypedResults.Ok(FormDto.From(await WithType(db).SingleAsync(x => x.Id == id)));
        })
            .WithName("UpdateForm")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
            await db.Forms.OwnedBy(user).Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : TypedResults.NoContent())
            .WithName("DeleteForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("{id:guid}/pdf", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db, TimeProvider time) =>
        {
            var q = await WithType(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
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
            return TypedResults.File(pdf, "application/pdf", ResponsePdf.FileName(q.FormType.Title, time.GetUtcNow().UtcDateTime));
        })
            .WithName("GetFormPdf")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        g.MapGet("by-token/{token:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, AppDbContext db) =>
            await WithType(db).FirstOrDefaultAsync(x => x.ShareToken == token) is { } q
                ? TypedResults.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model))
            .WithName("GetFormByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Latest submitted answers for the same type, used to pre-fill repeat assessments.
        // Public responses come from strangers: they neither receive nor supply them.
        g.MapGet("by-token/{token:guid}/prior-answers", async Task<Results<Ok<PriorAnswersDto>, ProblemHttpResult>> (Guid token, AppDbContext db) =>
        {
            var current = await db.Forms.Where(x => x.ShareToken == token)
                .Select(x => new { x.Id, x.FormTypeId, x.IsPublicResponse }).FirstOrDefaultAsync();
            if (current is null) return ApiResults.NotFound(Model);
            if (current.IsPublicResponse) return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse("{}")));

            var prior = await db.Forms
                .Where(x => x.FormTypeId == current.FormTypeId && x.SubmittedAt != null && x.Id != current.Id && !x.IsPublicResponse)
                .OrderByDescending(x => x.SubmittedAt)
                .Select(x => x.AnswersJson)
                .FirstOrDefaultAsync();
            return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse(prior ?? "{}")));
        })
            .WithName("GetPriorAnswers")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("by-token/{token:guid}/submit", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, SubmitFormRequest? req, AppDbContext db, TimeProvider time, ILoggerFactory logs) =>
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

            var form = FormDto.From(await WithType(db).SingleAsync(x => x.ShareToken == token));
            await FormEventCheck.RecordAsync(db, form.Id, answers, logs.CreateLogger("FormBuilder.Api.FormEvents"));
            return TypedResults.Ok(form);
        })
            .WithName("SubmitForm")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IQueryable<Form> WithType(AppDbContext db) =>
        db.Forms.AsNoTracking().Include(x => x.FormType);

    // Null passes: [Required] rejects it on POST, and on PATCH it means unchanged.
    // Another owner's type reads as missing.
    private static async Task<ValidationProblem?> MissingType(Guid? typeId, ClaimsPrincipal user, AppDbContext db) =>
        typeId is { } id && !await db.FormTypes.OwnedBy(user).AnyAsync(x => x.Id == id)
            ? ApiResults.Invalid("formTypeId", $"Form type \"{id}\" does not exist.")
            : null;
}
