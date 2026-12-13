using System.Security.Claims;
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

        g.MapGet("", async ([AsParameters] TypeListQuery query, ClaimsPrincipal user, TenantDbContext db) =>
            await db.FormTypes.AsNoTracking().OwnedBy(user).Filter(query).Sort(query).ToPageAsync(query, FormTypeDto.From))
            .WithName("ListFormTypes")
            .ProducesValidationProblem();

        // Every type the caller may create from, for a dropdown, so it has no pages. "mine" is
        // for the owner pages: own types only, and a 401 that sends an owner whose session
        // ended to login. Without it, the public types of other tenants are included.
        g.MapGet("options", async Task<Results<Ok<List<TypeOptionDto>>, ProblemHttpResult>> (ClaimsPrincipal user, TenantDbContext db, bool mine = false) =>
            mine && user.IsVisitor()
                ? ApiResults.SignInRequired()
                : TypedResults.Ok(await (mine ? db.FormTypes.OwnedBy(user) : db.FormTypes.UsableBy(user)).OrderBy(x => x.Title)
                    .Select(x => new TypeOptionDto(x.Id, x.Title, x.IsPublic)).ToListAsync()))
            .WithName("ListFormTypeOptions")
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        g.MapPost("", async Task<Created<FormTypeDto>> (CreateFormTypeRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var type = new FormType
            {
                Title = req.Title!.Trim(),
                FormJson = RequestText.Json(req.FormJson, "{}"),
                IsPublic = req.IsPublic ?? true,
                TenantId = user.TenantId(),
            };
            db.Add(type);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/form-types/{type.Id}", FormTypeDto.From(type));
        })
            .WithName("CreateFormType")
            .ProducesValidationProblem();

        g.MapGet("{id:guid}", async Task<Results<Ok<FormTypeDto>, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.FormTypes.AsNoTracking().OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id) is { } type
                ? TypedResults.Ok(FormTypeDto.From(type))
                : ApiResults.NotFound(Model))
            .WithName("GetFormType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapPatch("{id:guid}", async Task<Results<Ok<FormTypeDto>, ProblemHttpResult>> (Guid id, UpdateFormTypeRequest req, ClaimsPrincipal user, TenantDbContext db) =>
        {
            var type = await db.FormTypes.OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id);
            if (type is null) return ApiResults.NotFound(Model);

            if (req.Title is not null) type.Title = req.Title.Trim();
            type.FormJson = RequestText.Json(req.FormJson, type.FormJson);
            type.IsPublic = req.IsPublic ?? type.IsPublic;
            await db.SaveChangesAsync();
            return TypedResults.Ok(FormTypeDto.From(type));
        })
            .WithName("UpdateFormType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        g.MapDelete("{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, ClaimsPrincipal user, TenantDbContext db) =>
            await db.FormTypes.OwnedBy(user).Where(x => x.Id == id).ExecuteDeleteAsync() == 0
                ? ApiResults.NotFound(Model)
                : TypedResults.NoContent())
            .WithName("DeleteFormType")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
