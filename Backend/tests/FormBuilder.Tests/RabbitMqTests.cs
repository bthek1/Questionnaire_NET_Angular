using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;
using FormBuilder.FormApi.Messaging;
using Testcontainers.RabbitMq;

namespace FormBuilder.Tests;

public sealed class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4.4-management-alpine")
        .WithPortBinding(15672, assignRandomHostPort: true).Build();

    public string Url => _container.GetConnectionString();
    public string ManagementUrl => new UriBuilder(Url) { Scheme = "http", Port = _container.GetMappedPublicPort(15672) }.ToString();

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    // Stops the broker but not the container, which keeps its port.
    public Task StopBroker() => Control("stop_app");
    public Task StartBroker() => Control("start_app");

    private async Task Control(string command)
    {
        var done = await _container.ExecAsync(["rabbitmqctl", command]);
        Assert.True(done.ExitCode == 0, done.Stderr);
    }
}

// Two API instances on one database and one broker.
public class RabbitMqTests(PostgresFixture fx, RabbitMqFixture mq) : ApiTest(fx), IClassFixture<RabbitMqFixture>
{
    private WebApplicationFactory<Program> Instance(string? url = null) =>
        Fx.Factory.WithWebHostBuilder(b => b.UseSetting("RABBITMQ_URL", url ?? mq.Url));

    private static Task Connected(WebApplicationFactory<Program> instance, bool expected = true) =>
        Until(() => instance.Services.GetRequiredService<RabbitMqFormSignals>().Connected == expected);

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++) await Task.Delay(50);
        Assert.True(done());
    }

    private async Task<Form> SeedForm() => await Seed(new Form { FormTypeId = (await Seed(NewType())).Id });

    private static async Task Append(HttpClient client, Guid token, int seq, string tenant = Public)
    {
        var r = await client.PostAsJsonAsync($"{tenant}/forms/by-token/{token}/events", new
        {
            events = new[] { new { seq, type = "value_changed", at = "2026-01-01T00:00:00Z", payload = new { name = "q1", value = seq } } },
        });
        Assert.Equal(204, (int)r.StatusCode);
    }

    private static Task<HttpResponseMessage> Submit(HttpClient client, Guid token) =>
        client.PatchAsJsonAsync($"{Public}/forms/by-token/{token}/submit", new { answers = new { q1 = 1 } });

    // Skips what may come twice or unasked: pings, and the "look again" after a reconnect.
    private static async Task<FormSignalDto?> NextKnown(StreamReader stream)
    {
        while (await stream.Next() is { } message)
            if (message.Data.Seq is not null || message.Data.Submitted) return message.Data;
        return null;
    }

    [Fact]
    public async Task A_change_and_a_submit_on_one_instance_reach_a_stream_on_the_other()
    {
        await using var writer = Instance();
        await using var reader = Instance();
        var form = await SeedForm();
        var client = writer.CreateClient();
        await Connected(writer);
        await using var far = await StreamReader.Open(reader.CreateClient(), form.ShareToken);
        await using var near = await StreamReader.Open(client, form.ShareToken);
        await Connected(reader);

        await Append(client, form.ShareToken, 0);
        foreach (var stream in new[] { far, near })
        {
            Assert.Equal(new FormSignalDto(-1, false), await NextKnown(stream));
            Assert.Equal(new FormSignalDto(0, false), await NextKnown(stream));
        }

        Assert.Equal(200, (int)(await Submit(client, form.ShareToken)).StatusCode);
        foreach (var stream in new[] { far, near })
        {
            Assert.Equal(new FormSignalDto(null, true), await NextKnown(stream));
            Assert.Null(await stream.Next());
        }
    }

    [Fact]
    public async Task Changes_in_two_tenants_reach_only_the_streams_of_their_own_form()
    {
        var (_, other) = await OtherTenant();
        var otherId = Guid.Parse(other.Split('/')[^1]);
        var mine = await SeedForm();
        var type = NewType();
        type.TenantId = otherId;
        await Seed(type);
        var theirs = new Form { FormTypeId = type.Id };
        await using (var db = Db(otherId))
        {
            db.Add(theirs);
            await db.SaveChangesAsync();
        }
        await using var writer = Instance();
        await using var reader = Instance();
        var client = writer.CreateClient();
        // Their form is one event ahead, so a signal in the wrong stream shows a wrong seq.
        await Append(client, theirs.ShareToken, 0, other);
        await using var myStream = await StreamReader.Open(reader.CreateClient(), mine.ShareToken);
        await using var theirStream = await StreamReader.Open(reader.CreateClient(), theirs.ShareToken, other);
        await Connected(writer);
        await Connected(reader);

        await Append(client, theirs.ShareToken, 1, other);
        FormSignalDto? seen;
        do seen = await NextKnown(theirStream); while (seen is { Seq: 0 });
        Assert.Equal(new FormSignalDto(1, false), seen);
        await Append(client, mine.ShareToken, 0);

        Assert.Equal(new FormSignalDto(-1, false), await NextKnown(myStream));
        Assert.Equal(new FormSignalDto(0, false), await NextKnown(myStream));
    }

    [Fact]
    public async Task With_the_broker_down_writes_succeed_and_signals_come_back_with_it()
    {
        await using var writer = Instance();
        await using var reader = Instance();
        var (form, submitted) = (await SeedForm(), await SeedForm());
        var client = writer.CreateClient();
        await using var far = await StreamReader.Open(reader.CreateClient(), form.ShareToken);
        await using var near = await StreamReader.Open(client, form.ShareToken);
        await Connected(writer);
        await Connected(reader);
        Assert.Equal(new FormSignalDto(-1, false), await NextKnown(far));
        Assert.Equal(new FormSignalDto(-1, false), await NextKnown(near));

        await mq.StopBroker();
        try
        {
            await Connected(writer, false);
            await Connected(reader, false);
            await Append(client, form.ShareToken, 0);
            Assert.Equal(200, (int)(await Submit(client, submitted.ShareToken)).StatusCode);
            // The writer's own browsers do not need the broker.
            Assert.Equal(new FormSignalDto(0, false), await NextKnown(near));
        }
        finally
        {
            await mq.StartBroker();
        }

        // Every open page is told to look, whether or not the waiting signal arrives.
        var caughtUp = await far.Next();
        Assert.Equal("changed", caughtUp!.Value.Type);
        await Connected(writer);
        await Connected(reader);
        await Append(client, form.ShareToken, 1);
        FormSignalDto? last;
        do last = await NextKnown(far); while (last is { Seq: 0 });
        Assert.Equal(new FormSignalDto(1, false), last);
    }

    [Fact]
    public async Task An_api_without_a_reachable_broker_starts_and_serves()
    {
        await using var alone = Instance("amqp://localhost:1");
        var form = await SeedForm();
        var client = alone.CreateClient();
        await using var stream = await StreamReader.Open(client, form.ShareToken);
        Assert.Equal(new FormSignalDto(-1, false), await NextKnown(stream));

        await Append(client, form.ShareToken, 0);
        Assert.Equal(new FormSignalDto(0, false), await NextKnown(stream));
    }

    [Fact]
    public void A_long_outage_keeps_the_newest_signals_and_never_blocks_the_caller()
    {
        var log = new FakeLogger();
        using var streams = new RabbitMqFormSignals("amqp://localhost:1",
            Fx.Factory.Services.GetRequiredService<FormStreams>(), new Outbox(enabled: true), log);

        for (var seq = 0; seq < 1003; seq++) streams.Publish(new(Guid.NewGuid(), Guid.NewGuid(), seq));

        Assert.Equal(3, log.Warnings.Count(x => x.StartsWith("Dropped a live signal")));
    }

    private sealed class FakeLogger : ILogger<RabbitMqFormSignals>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
        {
            if (level == LogLevel.Warning) Warnings.Add(format(state, e));
        }
    }

    [Fact]
    public async Task An_unreadable_message_does_not_stop_the_consumer()
    {
        await using var instance = Instance();
        var form = await SeedForm();
        await using var stream = await StreamReader.Open(instance.CreateClient(), form.ShareToken);
        await Connected(instance);

        await using var connection = await new ConnectionFactory { Uri = new Uri(mq.Url) }.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        foreach (var body in new[] { "not json", "null", $$"""{"formId": "{{form.Id}}", "seq": 7}""" })
            await channel.BasicPublishAsync(Topology.Exchange, "form.changed", Encoding.UTF8.GetBytes(body));

        Assert.Equal(new FormSignalDto(-1, false), await NextKnown(stream));
        Assert.Equal(new FormSignalDto(7, false), await NextKnown(stream));
    }
}
