using FastEndpoints;
using Microsoft.AspNetCore.Http.HttpResults;

namespace EndpointStyles.Repr;

public static class ReprSetup
{
    public static IServiceCollection AddSampleRepr(this IServiceCollection services) =>
        services.AddFastEndpoints(o =>
        {
            o.DisableAutoDiscovery = true;
            o.Assemblies = [typeof(ReprSetup).Assembly];
        });

    public static IApplicationBuilder UseSampleRepr(this IApplicationBuilder app) =>
        app.UseFastEndpoints(c =>
        {
            // FastEndpoints has its own JSON settings too.
            ApiJson.Configure(c.Serializer.Options);
            // Its own validation errors are a list of { name, reason }. The Angular app reads the
            // ASP.NET shape, a map from field to messages, so build that instead.
            c.Errors.ResponseBuilder = (failures, _, _) => TypedResults.ValidationProblem(
                failures.GroupBy(f => char.ToLowerInvariant(f.PropertyName[0]) + f.PropertyName[1..])
                    .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).ToArray())).ProblemDetails;
        });
}
