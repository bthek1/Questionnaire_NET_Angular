using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Api;

public static class FormTypeEndpoints
{
    private const string Model = "Form type";

    public static void MapFormTypeEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/form-types").WithTags("Form types");

        g.MapGet("", async (AppDbContext db) =>
            (await db.FormTypes.AsNoTracking().OrderByDescending(x => x.CreatedAt).ToListAsync())
            .Select(FormTypeDto.From))
            .WithName("ListFormTypes");

        g.MapPost("", async Task<Created<FormTypeDto>> (CreateFormTypeRequest req, AppDbContext db) =>
        {
            var type = new FormType { Title = req.Title!.Trim(), FormJson = RequestText.Json(req.FormJson, "{}") };
            db.Add(type);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/form-types/{type.Id}/", FormTypeDto.From(type));
        })
            .WithName("CreateFormType")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<FormTypeDto>, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await db.FormTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? TypedResults.Ok(FormTypeDto.From(type))
                : ApiResults.NotFound(Model))
            .WithName("GetFormType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<FormTypeDto>, ProblemHttpResult>> (Guid id, UpdateFormTypeRequest req, AppDbContext db) =>
        {
            var type = await db.FormTypes.FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(Model);

            if (req.Title is not null) type.Title = req.Title.Trim();
            type.FormJson = RequestText.Json(req.FormJson, type.FormJson);
            await db.SaveChangesAsync();
            return TypedResults.Ok(FormTypeDto.From(type));
        })
            .WithName("UpdateFormType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, AppDbContext db) =>
            await db.FormTypes.Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : TypedResults.NoContent())
            .WithName("DeleteFormType")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
