using EndpointStyles.Controllers;
using EndpointStyles.Cqrs;
using EndpointStyles.Repr;
using EndpointStyles.VerticalSlices;

namespace EndpointStyles;

// To run the samples, copy them into the API (see README.md). Every route is under
// /api/samples/, so they run next to the real endpoints.
public static class EndpointStyleSamples
{
    public static IServiceCollection AddEndpointStyleSamples(this IServiceCollection services) =>
        services.AddSampleControllers().AddSampleRepr().AddSampleCqrs().AddSampleSlices();

    // After UseCurrentTenant, like the other endpoints: TenantDbContext needs the tenant.
    public static void MapEndpointStyleSamples(this WebApplication app)
    {
        app.MapControllers();
        app.UseSampleRepr();
        app.MapSampleCqrs();
        app.MapSampleSlices();
    }
}
