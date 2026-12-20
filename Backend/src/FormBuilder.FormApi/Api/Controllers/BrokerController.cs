using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using FormBuilder.FormApi.Messaging;

namespace FormBuilder.FormApi.Api;

// The state of RabbitMQ. It belongs to no owner, so access comes from a permission in the session.
[ApiController]
[Route("api/broker")]
[Tags("Broker")]
public sealed class BrokerController : ControllerBase
{
    [HttpGet]
    [EndpointName("GetBroker")]
    [ProducesProblem(StatusCodes.Status403Forbidden)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status503ServiceUnavailable)]
    public async Task<Results<Ok<BrokerDto>, ProblemHttpResult>> Get(BrokerInfo broker, [FromServices] ILogger<BrokerInfo> log, CancellationToken ct)
    {
        if (!User.May(AppClaims.ReadBroker))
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
    }
}

// The email about a submit needs a broker; the e2e suite skips that test without one.
// Development only (Program.cs).
[ApiController]
[Route("api/dev/broker")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class DevBrokerController : ControllerBase
{
    [HttpGet]
    public Ok<OutboxState> Get(Outbox outbox) => TypedResults.Ok(new OutboxState(outbox.Enabled));

    public record OutboxState(bool Enabled);
}
