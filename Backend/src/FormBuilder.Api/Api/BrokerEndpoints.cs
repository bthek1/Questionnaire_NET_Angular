using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using FormBuilder.Api.Data;
using FormBuilder.Api.Messaging;

namespace FormBuilder.Api.Api;

// The state of RabbitMQ. It belongs to no owner, so access comes from Broker:Admins.
public static class BrokerEndpoints
{
    public static void MapBrokerEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/broker", async Task<Results<Ok<BrokerDto>, ProblemHttpResult>> (
                ClaimsPrincipal principal, UserManager<AppUser> users, BrokerInfo broker, ILogger<BrokerInfo> log, CancellationToken ct) =>
            {
                if (await users.GetUserAsync(principal) is not { } user) return ApiResults.SignInRequired();
                if (!broker.Allows(user))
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
