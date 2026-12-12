using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

// Forms their owners listed for visitors without an account. These use their own DTOs:
// FormDto holds the answers and the share token, and the token reads the answers back.
// A private form answers 404, exactly like a missing one. The instance lists are the
// exception: they show that every form and battery exists, with its name and status.
public static class PublicFormEndpoints
{
    private const string Model = "Form";

    public static void MapPublicFormEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/public/forms").WithTags("Public forms").AllowAnonymous();

        g.MapGet("", async (AppDbContext db) =>
            await db.Forms.Where(x => x.IsPublic).OrderByDescending(x => x.CreatedAt)
                .Select(x => new PublicFormSummaryDto(x.Id, x.FormType.Title, x.Name, x.CreatedAt))
                .ToListAsync())
            .WithName("ListPublicForms");

        g.MapGet("{id:guid}", async Task<Results<Ok<PublicFormDto>, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await db.Forms.AsNoTracking().Include(x => x.FormType).FirstOrDefaultAsync(x => x.Id == id && x.IsPublic) is { } form
                ? TypedResults.Ok(PublicFormDto.From(form))
                : ApiResults.NotFound(Model))
            .WithName("GetPublicForm")
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Starts one visitor's response: a new form with its own share token, which only
        // this caller receives. From there the visitor is an ordinary respondent. The type
        // and name come from the listed form, so a visitor cannot create anything else.
        g.MapPost("{id:guid}/responses", async Task<Results<Created<PublicResponseDto>, ProblemHttpResult>> (Guid id, AppDbContext db) =>
        {
            var listed = await db.Forms.Where(x => x.Id == id && x.IsPublic)
                .Select(x => new { x.FormTypeId, x.Name }).FirstOrDefaultAsync();
            if (listed is null) return ApiResults.NotFound(Model);

            var response = new Form { FormTypeId = listed.FormTypeId, Name = listed.Name, IsPublicResponse = true };
            db.Add(response);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/forms/by-token/{response.ShareToken}", new PublicResponseDto(response.ShareToken));
        })
            .WithName("StartPublicForm")
            .RequireRateLimiting(AuthSetup.PublicStartPolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // Projected in SQL, so answers and share tokens are never read from the database.
        // Rows without an owner stay hidden until create-user claims them.
        app.MapGet("/api/public/form-instances", async (AppDbContext db) =>
            await db.Forms.Where(x => x.FormType.OwnerId != null).OrderByDescending(x => x.CreatedAt)
                .Select(x => new PublicFormInstanceDto(
                    x.Id, x.FormType.Title, x.Name, x.StartedAt, x.SubmittedAt, x.IsPublic, x.CreatedAt))
                .ToListAsync())
            .WithTags("Public forms").AllowAnonymous()
            .WithName("ListPublicFormInstances");

        app.MapGet("/api/public/battery-instances", async (AppDbContext db) =>
            await db.Batteries.Where(x => x.BatteryType.OwnerId != null).OrderByDescending(x => x.CreatedAt)
                .Select(x => new PublicBatteryInstanceDto(
                    x.Id, x.BatteryType.Title, x.Name,
                    x.Forms.OrderBy(f => f.BatteryOrder)
                        .Select(f => new PublicBatterySlotDto(f.FormType.Title, f.StartedAt, f.SubmittedAt)).ToList(),
                    x.Forms.Any() && x.Forms.All(f => f.SubmittedAt != null), x.CreatedAt))
                .ToListAsync())
            .WithTags("Public forms").AllowAnonymous()
            .WithName("ListPublicBatteryInstances");
    }
}
