using EndpointStyles.VerticalSlices.BatteryTypes;

namespace EndpointStyles.VerticalSlices;

public static class BatterySlices
{
    // The validation source generator only sees the endpoints of the compilation that calls
    // AddValidation(). The API's call does not cover the request types of this assembly.
    public static IServiceCollection AddSampleSlices(this IServiceCollection services) => services.AddValidation();

    // A new feature is a new file plus one line here. Larger codebases scan for an IEndpoint
    // interface instead of this list.
    public static void MapSampleSlices(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/samples/slices/battery-types").WithTags("Samples: vertical slices");
        GetBatteryType.Map(g);
        UpdateBatteryType.Map(g);
    }
}
