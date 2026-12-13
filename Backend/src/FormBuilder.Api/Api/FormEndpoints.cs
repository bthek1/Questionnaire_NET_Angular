using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;
using FormBuilder.Api.Live;
using FormBuilder.Api.Json;
using FormBuilder.Api.Messaging;
using FormBuilder.Api.Pdf;

namespace FormBuilder.Api.Api;

public static class FormEndpoints
{
    private const string Model = "Form";

    public static void MapFormEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/forms").WithTags("Forms");

        // An owner gets their own forms. A visitor without an account gets the forms of every
        // public type: the share token until the form is submitted, never the answers (FormDto.ForVisitor).
        g.MapGet("", async ([AsParameters] FormListQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await WithType(db).VisibleTo(user).Filter(query).Sort(query)
                .ToPageAsync(query, user.IsVisitor() ? FormDto.ForVisitor : (Func<Form, FormDto>)FormDto.From))
            .WithName("ListForms")
            .AllowAnonymous()
            .ProducesValidationProblem();

        // Per type, including the types without forms: a page of forms cannot be counted by the client.
        // Covers the same forms as the list above, so a visitor gets the public types of every owner.
        g.MapGet("counts", async (ClaimsPrincipal user, TenantDbContext db) =>
            await db.FormTypes.VisibleTo(user).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Select(x => new FormCountDto(x.Id, x.Title, db.Forms.Count(f => f.FormTypeId == x.Id)))
                .ToListAsync())
            .WithName("CountForms")
            .AllowAnonymous();

        // Anyone may create a form of a public type. It belongs to the owner of the type.
        g.MapPost("", async Task<Results<Created<FormDto>, ValidationProblem>> (CreateFormRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            if (await MissingType(req.FormTypeId, db.FormTypes.UsableBy(user)) is { } problem) return problem;

            var q = new Form
            {
                FormTypeId = req.FormTypeId!.Value,
                Name = req.Name?.Trim() ?? "",
                AnswersJson = RequestText.Json(req.Answers, "{}"),
                MetricsJson = RequestText.Json(req.Metrics, "{}"),
                CreatedByVisitor = user.IsVisitor() || !await db.FormTypes.OwnedBy(user).AnyAsync(x => x.Id == req.FormTypeId),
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

        g.MapGet("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await WithType(db).OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } q
                ? TypedResults.Ok(FormDto.From(q))
                : ApiResults.NotFound(Model))
            .WithName("GetForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateFormRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var q = await db.Forms.OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return ApiResults.NotFound(Model);
            if (await MissingType(req.FormTypeId, db.FormTypes.OwnedBy(user)) is { } problem) return problem;

            q.FormTypeId = req.FormTypeId ?? q.FormTypeId;
            q.Name = req.Name?.Trim() ?? q.Name;
            q.AnswersJson = RequestText.Json(req.Answers, q.AnswersJson);
            q.MetricsJson = RequestText.Json(req.Metrics, q.MetricsJson);
            await db.SaveChangesAsync();
            return TypedResults.Ok(FormDto.From(await WithType(db).SingleAsync(x => x.Id == id)));
        })
            .WithName("UpdateForm")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.Forms.OwnedBy(user).Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : TypedResults.NoContent())
            .WithName("DeleteForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapGet("{id:guid}/pdf", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db, TimeProvider time) =>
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

        // The share token of a form of a private type works only for its owner (ReachableBy).
        // Everyone could read the other tokens while the form was open, so after the submit it no
        // longer opens the answers for anyone but the owner.
        g.MapGet("by-token/{token:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, ClaimsPrincipal user, TenantDbContext db) =>
            await WithType(db).ReachableBy(user).FirstOrDefaultAsync(x => x.ShareToken == token) is { } q
                ? TypedResults.Ok(q.SubmittedAt is null || q.FormType.IsOwnedBy(user) ? FormDto.From(q) : FormDto.ForVisitor(q))
                : ApiResults.NotFound(Model))
            .WithName("GetFormByToken")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Someone outside the tenant renames the form they created. The token of an owner's form cannot: its
        // respondent was asked to answer, not to change the owner's list.
        g.MapPatch("by-token/{token:guid}", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, RenameRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var q = await db.Forms.Include(x => x.FormType).ReachableBy(user).FirstOrDefaultAsync(x => x.ShareToken == token && x.CreatedByVisitor);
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
        // Only for the owner: they are another person's answers, and everyone has the token of an
        // open form. Forms created by visitors never supply them.
        g.MapGet("by-token/{token:guid}/prior-answers", async Task<Results<Ok<PriorAnswersDto>, ProblemHttpResult>> (Guid token, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var current = await WithType(db).ReachableBy(user).FirstOrDefaultAsync(x => x.ShareToken == token);
            if (current is null) return ApiResults.NotFound(Model);
            if (!current.FormType.IsOwnedBy(user)) return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse("{}")));

            var prior = await db.Forms
                .Where(x => x.FormTypeId == current.FormTypeId && x.SubmittedAt != null && x.Id != current.Id && !x.CreatedByVisitor)
                .OrderByDescending(x => x.SubmittedAt)
                .Select(x => x.AnswersJson)
                .FirstOrDefaultAsync();
            return TypedResults.Ok(new PriorAnswersDto(ApiJson.Parse(prior ?? "{}")));
        })
            .WithName("GetPriorAnswers")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("by-token/{token:guid}/submit", async Task<Results<Ok<FormDto>, ProblemHttpResult>> (Guid token, SubmitFormRequest? req, ClaimsPrincipal user, TenantDbContext db, TimeProvider time, VisitorIdentity visitor, Outbox outbox, IFormSignals signals, ILoggerFactory logs) =>
        {
            if (!await db.Forms.ReachableBy(user).AnyAsync(x => x.ShareToken == token)) return ApiResults.NotFound(Model);

            var answers = RequestText.Json(req?.Answers, "{}");
            var metrics = RequestText.Json(req?.Metrics, "{}");
            var now = time.GetUtcNowMicros();
            var visitorId = visitor.GetOrCreate();

            // One conditional UPDATE, so two concurrent submits cannot both win. The submitted
            // event and the outbox message are in the same statement: they exist exactly when
            // the submit did. The payload is a FormSignal.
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
                    RETURNING q.id),
                message AS (
                    INSERT INTO outbox_messages (id, type, payload_json, created_at)
                    SELECT {Guid.CreateVersion7()}, {Topology.SubmittedKey},
                           jsonb_build_object('formId', id, 'seq', null, 'submitted', true), {now}
                    FROM submitted WHERE {outbox.Enabled})
                INSERT INTO form_events (form_id, type, payload_json, client_at, server_at, visitor_id)
                SELECT id, {FormEvent.Submitted}, {"{}"}::jsonb, {now}, {now}, {visitorId}::uuid FROM submitted
                """);
            if (updated == 0) return ApiResults.Conflict("This form was already submitted.");

            var form = FormDto.From(await WithType(db).SingleAsync(x => x.ShareToken == token));
            signals.Publish(new FormSignal(form.Id, Seq: null, Submitted: true));
            await FormEventCheck.RecordAsync(db, form.Id, answers, logs.CreateLogger("FormBuilder.Api.FormEvents"));
            return TypedResults.Ok(form);
        })
            .WithName("SubmitForm")
            .AllowAnonymous()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static IQueryable<Form> WithType(TenantDbContext db) =>
        db.Forms.AsNoTracking().Include(x => x.FormType);

    // Null passes: [Required] rejects it on POST, and on PATCH it means unchanged.
    // Another owner's type reads as missing.
    private static async Task<ValidationProblem?> MissingType(Guid? typeId, IQueryable<FormType> allowed) =>
        typeId is { } id && !await allowed.AnyAsync(x => x.Id == id)
            ? ApiResults.Invalid("formTypeId", $"Form type \"{id}\" does not exist.")
            : null;
}
