using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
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

        // An owner gets their own forms. A visitor without an account gets the forms of every
        // owner, without answers or share tokens (FormDto.ForVisitor).
        g.MapGet("", async ([AsParameters] FormListQuery query, ClaimsPrincipal user, AppDbContext db) =>
            await WithType(db).VisibleTo(user).Filter(query).Sort(query)
                .ToPageAsync(query, user.IsVisitor() ? FormDto.ForVisitor : (Func<Form, FormDto>)FormDto.From))
            .WithName("ListForms")
            .AllowAnonymous()
            .ProducesValidationProblem();

        // Per type, including the types without forms: a page of forms cannot be counted by the client.
        // Covers the same forms as the list above, so a visitor gets the types of every owner.
        g.MapGet("counts", async (ClaimsPrincipal user, AppDbContext db) =>
            await db.FormTypes.UsableBy(user).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Select(x => new FormCountDto(x.Id, x.Title, db.Forms.Count(f => f.FormTypeId == x.Id)))
                .ToListAsync())
            .WithName("CountForms")
            .AllowAnonymous();

        // A visitor may create a form of any type. It is marked IsPublicResponse: the caller
        // gets the share token, so the form must not receive earlier answers of the same type.
        // An owner's form is public unless they say otherwise; a visitor's never is.
        g.MapPost("", async Task<Results<Created<FormDto>, ValidationProblem>> (CreateFormRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            if (await MissingType(req.FormTypeId, db.FormTypes.UsableBy(user)) is { } problem) return problem;
            if (user.IsVisitor() && req.IsPublic is true)
                return ApiResults.Invalid("isPublic", "Only the owner can make a form public.");

            var q = new Form
            {
                FormTypeId = req.FormTypeId!.Value,
                Name = req.Name?.Trim() ?? "",
                AnswersJson = RequestText.Json(req.Answers, "{}"),
                MetricsJson = RequestText.Json(req.Metrics, "{}"),
                IsPublic = req.IsPublic ?? !user.IsVisitor(),
                IsPublicResponse = user.IsVisitor(),
            };
            db.Add(q);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/forms/{q.Id}", FormDto.From(await WithType(db).SingleAsync(x => x.Id == q.Id)));
        })
            .WithName("CreateForm")
            .AllowAnonymous()
            .RequireRateLimiting(AuthSetup.VisitorWritePolicy)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesValidationProblem();

        // The owner gets everything; anyone else gets the preview of a public form. Signed out,
        // a private form is 401 like a missing one, so an owner whose session ended is sent to login.
        g.MapGet("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, AppDbContext db) =>
        {
            if (!user.IsVisitor() && await WithType(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } own)
                return TypedResults.Ok(FormDto.From(own));
            if (await WithType(db).FirstOrDefaultAsync(x => x.Id == id && x.IsPublic) is { } open)
                return TypedResults.Ok(FormDto.ForVisitor(open));
            return user.IsVisitor() ? ApiResults.SignInRequired() : ApiResults.NotFound(Model);
        })
            .WithName("GetForm")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Starts one visitor's response to a public form: a new form with its own share token,
        // which only this caller receives. From there the visitor is an ordinary respondent.
        // The type and name come from the public form, so a visitor cannot create anything else.
        g.MapPost("{id:guid}/responses", async Task<Results<Created<PublicResponseDto>, ProblemHttpResult>> (Guid id, AppDbContext db) =>
        {
            var open = await db.Forms.Where(x => x.Id == id && x.IsPublic)
                .Select(x => new { x.FormTypeId, x.Name }).FirstOrDefaultAsync();
            if (open is null) return ApiResults.NotFound(Model);

            var response = new Form { FormTypeId = open.FormTypeId, Name = open.Name, IsPublicResponse = true };
            db.Add(response);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/forms/by-token/{response.ShareToken}", new PublicResponseDto(response.Id, response.ShareToken));
        })
            .WithName("StartForm")
            .AllowAnonymous()
            .RequireRateLimiting(AuthSetup.VisitorWritePolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        g.MapPatch("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateFormRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            var q = await db.Forms.OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            if (await MissingType(req.FormTypeId, db.FormTypes.OwnedBy(user)) is { } problem) return problem;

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

        // A visitor renames the form they created. The token of an owner's form cannot: its
        // respondent was asked to answer, not to change the owner's list.
        g.MapPatch("by-token/{token:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, RenameRequest req, AppDbContext db) =>
        {
            var q = await db.Forms.Include(x => x.FormType).FirstOrDefaultAsync(x => x.ShareToken == token && x.IsPublicResponse);
            if (q is null) return ApiResults.NotFound(Model);
            if (q.SubmittedAt is not null) return ApiResults.Conflict("This form was already submitted.");

            q.Name = req.Name?.Trim() ?? q.Name;
            await db.SaveChangesAsync();
            return TypedResults.Ok(FormDto.From(q));
        })
            .WithName("RenameFormByToken")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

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

        g.MapPatch("by-token/{token:guid}/submit", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, SubmitFormRequest? req, AppDbContext db, TimeProvider time, VisitorIdentity visitor, ILoggerFactory logs) =>
        {
            if (!await db.Forms.AnyAsync(x => x.ShareToken == token)) return ApiResults.NotFound(Model);

            var answers = RequestText.Json(req?.Answers, "{}");
            var metrics = RequestText.Json(req?.Metrics, "{}");
            var now = time.GetUtcNowMicros();
            var visitorId = visitor.GetOrCreate();

            // One conditional UPDATE, so two concurrent submits cannot both win. The submitted
            // event is in the same statement: it exists exactly when the submit did.
            // Raw SQL because EF 10 ExecuteUpdate cannot set a column from a navigation.
            var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
                WITH submitted AS (
                    UPDATE forms AS q
                    SET answers_json = {answers}::jsonb,
                        metrics_json = {metrics}::jsonb,
                        form_json_snapshot = t.form_json,
                        submitted_at = {now},
                        updated_at = {now}
                    FROM form_types AS t
                    WHERE t.id = q.form_type_id AND q.share_token = {token} AND q.submitted_at IS NULL
                    RETURNING q.id)
                INSERT INTO form_events (form_id, type, payload_json, client_at, server_at, visitor_id)
                SELECT id, {FormEvent.Submitted}, {"{}"}::jsonb, {now}, {now}, {visitorId}::uuid FROM submitted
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
    private static async Task<ValidationProblem?> MissingType(Guid? typeId, IQueryable<FormType> allowed) =>
        typeId is { } id && !await allowed.AnyAsync(x => x.Id == id)
            ? ApiResults.Invalid("formTypeId", $"Form type \"{id}\" does not exist.")
            : null;
}
