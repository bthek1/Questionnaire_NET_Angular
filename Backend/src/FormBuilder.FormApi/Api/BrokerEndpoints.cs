using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using FormBuilder.FormApi.Messaging;

namespace FormBuilder.FormApi.Api;

// The state of RabbitMQ. It belongs to no owner, so access comes from a permission in the session.
public static class BrokerEndpoints
{
    public static void MapBrokerEndpoints(this IEndpointRouteBuilder app)
    {
        // The email about a submit needs a broker; the e2e suite skips that test without one.
        if (app.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
            app.MapGet("/api/dev/broker", (Outbox outbox) => Results.Ok(new { outbox.Enabled }))
                .AllowAnonymous()
                .ExcludeFromDescription();

        app.MapGet("/api/broker", async Task<Results<Ok<BrokerDto>, ProblemHttpResult>> (
                ClaimsPrincipal user, BrokerInfo broker, ILogger<BrokerInfo> log, CancellationToken ct) =>
            {
                if (!user.May(AppClaims.ReadBroker))
                    return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: "Your account may not see RabbitMQ.");
                if (!broker.Configured)
                    return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: "This API runs without RabbitMQ.");
                try
                {
                    return TypedResults.Ok(await broker.Read(ct));
                }
                catch (BrokerUnavailableException e)
                {
                    log.LogWarning("Could not read the state of RabbitMQ: {Reason}", e.InnerException!.Message);
                    return TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: e.Message);
                }
            })
            .WithTags("Broker")
            .WithName("GetBroker")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }
}
