using EndpointStyles.Shared;
using FastEndpoints;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace EndpointStyles.Repr;

// Style 2: REPR (Request, Endpoint, Response) with FastEndpoints. One class per operation.
// Configure() holds what the Minimal API chain holds (route, name, tags), ExecuteAsync the handler.
// Route values bind onto the request class by name.
public sealed class GetBatteryTypeRequest
{
    public Guid Id { get; init; }
}

public sealed class GetBatteryType(TenantDbContext db)
    : Endpoint<GetBatteryTypeRequest, Results<Ok<BatteryTypeDto>, ProblemHttpResult>>
{
    public override void Configure()
    {
        Get("/api/samples/repr/battery-types/{id:guid}");
        Description(b => b.WithName("SampleReprGetBatteryType").WithTags("Samples: REPR"));
    }

    public override async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult>> ExecuteAsync(GetBatteryTypeRequest req, CancellationToken ct) =>
        await db.BatteryTypes.AsNoTracking().OwnedBy(User).FirstOrDefaultAsync(x => x.Id == req.Id, ct) is { } type
            ? TypedResults.Ok(BatteryTypeDto.From(type))
            : ApiResults.NotFound(BatteryTypeRules.NotFound);
}
