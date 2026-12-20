using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace FormBuilder.Common;

// MVC settings that keep the contract of the Minimal API endpoints the controllers replaced
// (issue #25): the same JSON options, error keys, messages and problem bodies.
public static class ApiControllers
{
    // Every model binding message is this text, so the 400 can tell a value that could not be
    // read (Minimal APIs answered a plain Bad Request) from a rule that failed (a validation problem).
    private const string Unreadable = "\0unreadable";

    public static IMvcBuilder AddApiControllers(this IServiceCollection services) =>
        services.AddControllers(o =>
            {
                // Error keys from the JSON names ("title"), not the C# names ("Title").
                o.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider());
                // MVC would walk the properties of a JsonElement and throw on an undefined one.
                o.ModelMetadataDetailsProviders.Add(new SuppressChildValidationMetadataProvider(typeof(JsonElement)));
                var m = o.ModelBindingMessageProvider;
                m.SetAttemptedValueIsInvalidAccessor((_, _) => Unreadable);
                m.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => Unreadable);
                m.SetUnknownValueIsInvalidAccessor(_ => Unreadable);
                m.SetNonPropertyUnknownValueIsInvalidAccessor(() => Unreadable);
                m.SetValueIsInvalidAccessor(_ => Unreadable);
                m.SetValueMustBeANumberAccessor(_ => Unreadable);
                m.SetNonPropertyValueMustBeANumberAccessor(() => Unreadable);
                m.SetValueMustNotBeNullAccessor(_ => Unreadable);
                m.SetMissingBindRequiredValueAccessor(_ => Unreadable);
                m.SetMissingKeyOrValueAccessor(() => Unreadable);
                m.SetMissingRequestBodyRequiredValueAccessor(() => Unreadable);
            })
            // MVC has its own JSON settings; ConfigureHttpJsonOptions does not reach them.
            .AddJsonOptions(o => ApiJson.Configure(o.JsonSerializerOptions))
            // The document would list "application/*+json" next to "application/json" for every body.
            .AddMvcOptions(o => o.InputFormatters.OfType<SystemTextJsonInputFormatter>().Single().SupportedMediaTypes.Remove("application/*+json"))
            .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = context => new ResultAction(Invalid(context.ModelState)));

    private static IResult Invalid(ModelStateDictionary state)
    {
        var failed = state.Where(e => e.Value!.Errors.Count > 0).ToList();
        // A JSON reader error is keyed by its JSON path ("$.title").
        if (failed.Any(e => e.Key.StartsWith('$') || e.Value!.Errors.Any(x => x.ErrorMessage == Unreadable)))
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest);
        return TypedResults.ValidationProblem(failed.ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x => x.ErrorMessage).ToArray()));
    }

    // Leaves a controller out, so its routes do not exist at all: a test helper outside Development
    // answers as any unknown URL.
    public static IMvcBuilder Without<TController>(this IMvcBuilder mvc, bool when) where TController : ControllerBase =>
        when ? mvc.AddMvcOptions(o => o.Conventions.Add(new WithoutController(typeof(TController)))) : mvc;

    private sealed class WithoutController(Type type) : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            foreach (var controller in application.Controllers.Where(c => c.ControllerType == type).ToList())
                application.Controllers.Remove(controller);
        }
    }

    private sealed class ResultAction(IResult result) : IActionResult
    {
        public Task ExecuteResultAsync(ActionContext context) => result.ExecuteAsync(context.HttpContext);
    }
}

// The document entries of a problem that the return type cannot show, such as the 404 of an
// unknown tenant from the middleware or the 429 of the rate limiter.
public sealed class ProducesProblemAttribute(int statusCode)
    : ProducesResponseTypeAttribute(typeof(ProblemDetails), statusCode, "application/problem+json");

public sealed class ProducesValidationProblemAttribute()
    : ProducesResponseTypeAttribute(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json");
