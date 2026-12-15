using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Messaging;

namespace FormBuilder.Api.Tests;

// GET /api/broker, against a real broker and its management API.
public class BrokerTests(PostgresFixture fx, RabbitMqFixture mq) : ApiTest(fx), IClassFixture<RabbitMqFixture>
{
    private WebApplicationFactory<Program> Instance(string? admins = "*", string? url = null, string? management = null) =>
        Fx.Factory.WithWebHostBuilder(b => b
            .UseSetting("RABBITMQ_URL", url ?? mq.Url)
            .UseSetting(BrokerInfo.ManagementUrl, management ?? mq.ManagementUrl)
            .UseSetting(TenantClaims.BrokerAdmins, admins));

    // The permission is in the session, so the host under test must start it.
    private static async Task<HttpClient> Owner(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        Assert.Equal(200, (int)(await LogIn(client, PostgresFixture.OwnerEmail)).StatusCode);
        return client;
    }

    private static async Task<bool?> CanSeeBroker(HttpClient client) =>
        (bool?)(await Body(await client.GetAsync("/api/auth/me")))["canSeeBroker"];

    [Fact]
    public async Task Shows_the_connections_channels_queues_and_settings_of_the_api()
    {
        await using var host = Instance();
        var client = await Owner(host);

        // The services connect in the background, and the broker collects statistics every 5 s.
        JsonNode body = null!;
        for (var i = 0; i < 100; i++)
        {
            body = await Body(await client.GetAsync("/api/broker"));
            if (body["connections"] is JsonArray { Count: 3 } c && c.All(x => (string?)x!["client"] is { } n && n.StartsWith("form-builder"))
                && body["channels"] is JsonArray { Count: 3 } ch && ch.Any(x => (long?)x!["prefetch"] == 10)
                && body["queues"] is JsonArray { Count: 3 } q && q.Count(x => (long?)x!["consumers"] == 1) == 2
                && (long?)body["nodes"]![0]!["memoryUsed"] > 0) break;
            await Task.Delay(200);
        }

        Assert.StartsWith("4.4", (string?)body["version"]);
        var connections = body["connections"]!.AsArray();
        Assert.Equal(["OutboxDispatcher", "OwnerEmailWorker", "RabbitMqFormSignals"],
            connections.Select(c => ((string)c!["client"]!).Split(' ')[1]));
        Assert.All(connections, c =>
        {
            Assert.Equal("running", (string?)c!["state"]);
            Assert.Equal(1, (long?)c["channels"]);
            Assert.NotNull(c["connectedAt"]);
        });

        var channels = body["channels"]!.AsArray();
        Assert.True((bool?)channels.Single(c => ((string)c!["client"]!).Contains("OutboxDispatcher"))!["confirms"]);
        Assert.Equal(10, (long?)channels.Single(c => ((string)c!["client"]!).Contains("OwnerEmailWorker"))!["prefetch"]);
        Assert.Equal([Topology.OwnerEmailQueue],
            channels.Single(c => ((string)c!["client"]!).Contains("OwnerEmailWorker"))!["queues"]!.AsArray().Select(q => (string?)q));

        var email = body["queues"]!.AsArray().Single(q => (string?)q!["name"] == Topology.OwnerEmailQueue)!;
        Assert.Equal("quorum", (string?)email["type"]);
        Assert.Contains(email["arguments"]!.AsArray(), a => (string?)a!["name"] == "x-delivery-limit" && (string?)a["value"] == "4");

        var exchange = Assert.Single(body["exchanges"]!.AsArray())!;
        Assert.Equal(Topology.Exchange, (string?)exchange["name"]);
        Assert.Equal(["form.*", "tenant.notify"], exchange["bindings"]!.AsArray().Select(b => (string?)b!["routingKey"]));

        var node = Assert.Single(body["nodes"]!.AsArray())!;
        Assert.True((long?)node["memoryUsed"] > 0);
        Assert.False((bool?)node["memoryAlarm"]);
        var settings = body["settings"]!.AsArray().ToDictionary(s => (string)s!["name"]!, s => (string)s!["value"]!);
        Assert.Equal("classic", settings["Default queue type"]);
        Assert.Contains("amqp 5672", settings["Listeners"]);
        Assert.Equal("none", settings["Policies"]);
        Assert.DoesNotContain("password", body.ToJsonString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Only_a_listed_and_confirmed_account_may_see_it()
    {
        // The fixture owner is confirmed. A registered account is not.
        await using var listed = Instance($"someone@example.com, {PostgresFixture.OwnerEmail.ToUpperInvariant()}");
        Assert.Equal(200, (int)(await (await Owner(listed)).GetAsync("/api/broker")).StatusCode);
        Assert.True(await CanSeeBroker(await Owner(listed)));

        await using var unconfirmed = Instance("squatter@example.com");
        var client = unconfirmed.CreateClient();
        await Register(client, "squatter@example.com");
        await LogIn(client, "squatter@example.com");
        await AssertProblem(await client.GetAsync("/api/broker"), 403, "Your account may not see RabbitMQ.");
        Assert.False(await CanSeeBroker(client));
    }

    [Fact]
    public async Task Without_the_setting_nobody_may_see_it()
    {
        await using var host = Instance(admins: "");
        await AssertProblem(await (await Owner(host)).GetAsync("/api/broker"), 403, "Your account may not see RabbitMQ.");
        Assert.False(await CanSeeBroker(await Owner(host)));
    }

    // Until the session asks the users again, at most 5 minutes later, it keeps what it was given.
    [Fact]
    public async Task A_confirmed_address_gets_the_permission_when_the_session_is_checked_again()
    {
        await using var host = Instance("late@example.com").WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero)));
        var client = host.CreateClient();
        await Register(client, "late@example.com");
        await LogIn(client, "late@example.com");
        Assert.Equal(403, (int)(await client.GetAsync("/api/broker")).StatusCode);

        await using (var db = Catalog())
            await db.Users.Where(x => x.Email == "late@example.com").ExecuteUpdateAsync(x => x.SetProperty(u => u.EmailConfirmed, true));

        Assert.Equal(200, (int)(await client.GetAsync("/api/broker")).StatusCode);
    }

    [Fact]
    public async Task Without_a_broker_it_is_404()
    {
        await using var host = Instance(url: "", management: "");
        await AssertProblem(await (await Owner(host)).GetAsync("/api/broker"), 404, "This API runs without RabbitMQ.");
        Assert.False(await CanSeeBroker(await Owner(host)));
    }

    [Theory]
    // Nothing listens on port 1. Without a management URL, the address comes from RABBITMQ_URL.
    [InlineData("http://localhost:1", "RabbitMQ does not answer.")]
    [InlineData("wrong login", "RabbitMQ refused the login. Its user needs the monitoring tag.")]
    public async Task A_broker_that_cannot_answer_is_503(string management, string detail)
    {
        if (management == "wrong login") management = new UriBuilder(mq.ManagementUrl) { Password = "wrong" }.ToString();
        await using var host = Instance(management: management);

        await AssertProblem(await (await Owner(host)).GetAsync("/api/broker"), 503, detail);
    }

    [Theory]
    [InlineData("amqp://ada:p%40ss@broker:5672", "http://broker:15672/api/overview", "ada:p@ss")]
    [InlineData("amqps://broker", "https://broker:15671/api/overview", "guest:guest")]
    public async Task The_management_address_comes_from_the_broker_url(string url, string expected, string login)
    {
        var requests = new Recorder();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["RABBITMQ_URL"] = url }).Build();

        await Assert.ThrowsAsync<BrokerUnavailableException>(() =>
            new BrokerInfo(new HttpClient(requests), config, TimeProvider.System).Read(default));

        var first = requests.Seen[0];
        Assert.Equal(expected, first.RequestUri!.ToString());
        Assert.Equal(login, System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(first.Headers.Authorization!.Parameter!)));
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Seen) Seen.Add(request);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway));
        }
    }
}
