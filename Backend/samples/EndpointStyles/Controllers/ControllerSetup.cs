using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace EndpointStyles.Controllers;

public static class ControllerSetup
{
    public static IServiceCollection AddSampleControllers(this IServiceCollection services)
    {
        services.AddControllers(o =>
                // Validation keys from the JSON names ("title"), not the C# names ("Title"),
                // as the Minimal API endpoints give them.
                o.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider()))
            // MVC finds controllers in the entry assembly and the assemblies it references.
            // FormBuilder.FormApi does not reference this one.
            .AddApplicationPart(typeof(ControllerSetup).Assembly)
            // MVC has its own JSON settings; ConfigureHttpJsonOptions does not reach them.
            .AddJsonOptions(o => ApiJson.Configure(o.JsonSerializerOptions));
        return services;
    }
}
