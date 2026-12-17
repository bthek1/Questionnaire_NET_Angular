using System.Security.Claims;
using EndpointStyles.Shared;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.VerticalSlices.BatteryTypes;

// Style 4: vertical slice. One file holds one feature: its route, its request, its response and
// its handler. The slice owns its response type and selects only the columns it needs, so a
// change to one feature touches one file. Slices may share domain rules, never each other's types.
public static class GetBatteryType
{
    public sealed record Response(Guid Id, string Title, string? Description, List<Guid> FormTypeIds, DateTime UpdatedAt);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("{id:guid}", Handle)
            .WithName("SampleSliceGetBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static async Task<Results<Ok<Response>, ProblemHttpResult>> Handle(Guid id, ClaimsPrincipal user, TenantDbContext db, CancellationToken ct) =>
        await db.BatteryTypes.OwnedBy(user).Where(x => x.Id == id)
            .Select(x => new Response(x.Id, x.Title, x.Description, x.FormTypeIds, x.UpdatedAt))
            .FirstOrDefaultAsync(ct) is { } found
            ? TypedResults.Ok(found)
            : ApiResults.NotFound(BatteryTypeRules.NotFound);
}
