using System.Diagnostics;
using System.Security.Claims;
using EndpointStyles.Shared;
using FormBuilder.FormApi.Api;
using Microsoft.AspNetCore.Http.HttpResults;

namespace EndpointStyles.Cqrs;

// Style 3: CQRS through a mediator. The endpoints are thin: build a query or command, send it,
// map the outcome to HTTP. They depend on IMediator only, never on the DbContext.
public static class CqrsEndpoints
{
    public static IServiceCollection AddSampleCqrs(this IServiceCollection services)
    {
        services.AddScoped<IMediator, Mediator>();
        // MediatR scans an assembly for these; written out here so nothing is hidden.
        services.AddScoped<IRequestHandler<GetBatteryTypeQuery, Outcome<BatteryTypeDto>>, GetBatteryTypeHandler>();
        services.AddScoped<IRequestHandler<UpdateBatteryTypeCommand, Outcome<BatteryTypeDto>>, UpdateBatteryTypeHandler>();
        // Open generic: one registration wraps every request type.
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        return services;
    }

    public static void MapSampleCqrs(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/samples/cqrs/battery-types").WithTags("Samples: CQRS");

        g.MapGet("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
            ToHttp(await mediator.Send(new GetBatteryTypeQuery(id, user), ct), BatteryTypeRules.NotFound))
            .WithName("SampleCqrsGetBatteryType")
            .ProducesProblem(StatusCodes.Status404NotFound);

        // The body is the API's own request record, so AddValidation() still checks it first.
        g.MapPatch("{id:guid}", async Task<Results<Ok<BatteryTypeDto>, ProblemHttpResult, ValidationProblem>> (Guid id, UpdateBatteryTypeRequest req, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
            ToHttp(await mediator.Send(new UpdateBatteryTypeCommand(id, req.Title, req.Description, req.FormTypeIds, user), ct), BatteryTypeRules.NotFound))
            .WithName("SampleCqrsUpdateBatteryType")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    // The one place that knows how an outcome looks on the wire.
    private static Results<Ok<T>, ProblemHttpResult, ValidationProblem> ToHttp<T>(Outcome<T> outcome, string resource) => outcome switch
    {
        Outcome<T>.Done done => TypedResults.Ok(done.Value),
        Outcome<T>.Missing => ApiResults.NotFound(resource),
        Outcome<T>.Invalid bad => ApiResults.Invalid(bad.Field, bad.Messages),
        _ => throw new UnreachableException(),
    };
}
