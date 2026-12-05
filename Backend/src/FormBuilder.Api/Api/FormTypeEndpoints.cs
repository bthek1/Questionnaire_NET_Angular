using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

public static class FormTypeEndpoints
{
    private const string Model = "Form type";

    public static void MapFormTypeEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/form-types");

        g.MapGet("", async (AppDbContext db) =>
            (await db.FormTypes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(FormTypeDto.From));

        g.MapPost("", async (CreateFormTypeRequest req, AppDbContext db) =>
        {
            var type = new FormType { Title = req.Title!.Trim(), FormJson = RequestText.Json(req.FormJson, "{}") };
            db.Add(type);
            await db.SaveChangesAsync();
            return ApiResults.Created(FormTypeDto.From(type));
        });

        g.MapGet("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.FormTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? Results.Ok(FormTypeDto.From(type))
                : ApiResults.NotFound(Model));

        g.MapPatch("{id:guid}", async (Guid id, UpdateFormTypeRequest req, AppDbContext db) =>
        {
            var type = await db.FormTypes.FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(Model);

            if (req.Title is not null) type.Title = req.Title.Trim();
            type.FormJson = RequestText.Json(req.FormJson, type.FormJson);
            await db.SaveChangesAsync();
            return Results.Ok(FormTypeDto.From(type));
        });

        g.MapDelete("{id:guid}", async (Guid id, AppDbContext db) =>
            await db.FormTypes.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : Results.NoContent());
    }
}
