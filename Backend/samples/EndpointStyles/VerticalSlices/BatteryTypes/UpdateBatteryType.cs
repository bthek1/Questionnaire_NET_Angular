using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using EndpointStyles.Shared;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.VerticalSlices.BatteryTypes;

public static class UpdateBatteryType
{
    // The slice's own request: AddValidation() in BatterySlices runs its attributes.
    public sealed record Request(
        [NotBlank, MaxLength(255)] string? Title = null,
        string? Description = null,
        List<Guid>? FormTypeIds = null);

    public sealed record Response(Guid Id, string Title, string? Description, List<Guid> FormTypeIds, DateTime UpdatedAt);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapPatch("{id:guid}", Handle)
            .WithName("SampleSliceUpdateBatteryType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<Results<Ok<Response>, ProblemHttpResult, ValidationProblem>> Handle(
        Guid id, Request req, ClaimsPrincipal user, TenantDbContext db, CancellationToken ct)
    {
        var type = await db.BatteryTypes.OwnedBy(user).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (type is null) return ApiResults.NotFound(BatteryTypeRules.NotFound);
        if (await BatteryTypeRules.MissingFormTypes(req.FormTypeIds, user, db, ct) is { Length: > 0 } errors)
            return ApiResults.Invalid("formTypeIds", errors);

        BatteryTypeRules.Apply(type, req.Title, req.Description, req.FormTypeIds);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new Response(type.Id, type.Title, type.Description, type.FormTypeIds, type.UpdatedAt));
    }
}
