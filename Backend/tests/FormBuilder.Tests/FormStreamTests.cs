using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using FormBuilder.FormApi.Api;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Live;

namespace FormBuilder.Tests;

// One open stream, read like a browser reads it.
public sealed class StreamReader(HttpResponseMessage response, IAsyncEnumerator<SseItem<FormSignalDto>> items) : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public HttpResponseMessage Response { get; } = response;

    public static async Task<StreamReader> Open(HttpClient client, Guid token, string tenant = ApiTest.Public)
    {
        var r = await client.GetAsync(Url(token, tenant), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(200, (int)r.StatusCode);
        var parser = SseParser.Create(await r.Content.ReadAsStreamAsync(),
            (_, data) => JsonSerializer.Deserialize<FormSignalDto>(data, JsonSerializerOptions.Web)!);
        return new StreamReader(r, parser.EnumerateAsync().GetAsyncEnumerator());
    }

    public static string Url(Guid token, string tenant = ApiTest.Public) => $"{tenant}/forms/by-token/{token}/commands/stream";

    // The next message, or null at the end of the stream.
    public async Task<(string Type, FormSignalDto Data)?> Next() =>
        await items.MoveNextAsync().AsTask().WaitAsync(Patience) ? (items.Current.EventType, items.Current.Data) : null;

    public ValueTask DisposeAsync()
    {
        // Not the enumerator: it may still wait for the next message.
        Response.Dispose();
        return ValueTask.CompletedTask;
    }
}

public class FormStreamTests(PostgresFixture fx) : ApiTest(fx)
{
    private static (string, FormSignalDto) Changed(int? seq, bool submitted = false) => ("changed", new(seq, submitted));

    private async Task<Form> SeedForm(DateTime? submittedAt = null)
    {
        var type = await Seed(NewType());
        return await Seed(new Form { FormTypeId = type.Id, SubmittedAt = submittedAt });
    }

    private Task<HttpResponseMessage> Append(Guid token, object value, params int[] seqs) =>
        Anonymous.PostAsJsonAsync($"{Public}/forms/by-token/{token}/commands", new
        {
            commands = seqs.Select(seq => new { seq, command = "ChangeAnswer", at = "2026-01-01T00:00:00Z", payload = new { name = "q1", value } }),
        });

    private ApiHosts Host(string setting, string value) =>
        Fx.Hosts.WithWebHostBuilder(b => b.UseSetting(setting, value));

    [Fact]
    public async Task It_starts_with_the_latest_stored_seq_and_holds_no_answers()
    {
        var empty = await SeedForm();
        var started = await SeedForm();
        Assert.Equal(204, (int)(await Append(started.ShareToken, "secret answer", 0, 1, 2)).StatusCode);

        await using var a = await StreamReader.Open(Anonymous, empty.ShareToken);
        await using var b = await StreamReader.Open(Anonymous, started.ShareToken);

        Assert.Equal(Changed(-1), await a.Next());
        Assert.Equal(Changed(2), await b.Next());
        Assert.Equal("text/event-stream", b.Response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no", b.Response.Headers.GetValues("X-Accel-Buffering").Single());
        Assert.True(b.Response.Headers.CacheControl!.NoCache);
    }

    [Fact]
    public async Task An_append_signals_every_open_stream_of_that_form_only()
    {
        var form = await SeedForm();
        var other = await SeedForm();
        await using var a = await StreamReader.Open(Anonymous, form.ShareToken);
        await using var b = await StreamReader.Open(Client, form.ShareToken);
        await using var c = await StreamReader.Open(Anonymous, other.ShareToken);
        foreach (var stream in new[] { a, b, c }) Assert.Equal(Changed(-1), await stream.Next());

        await Append(form.ShareToken, "x", 0, 1);
        await Append(other.ShareToken, "x", 0);

        Assert.Equal(Changed(1), await a.Next());
        Assert.Equal(Changed(1), await b.Next());
        Assert.Equal(Changed(0), await c.Next());
    }

    // Signals are sent after the row lock is released, so they can arrive out of order.
    [Fact]
    public async Task Of_many_writers_at_once_the_highest_seq_reaches_the_stream()
    {
        var form = await SeedForm();
        await using var stream = await StreamReader.Open(Anonymous, form.ShareToken);
        Assert.Equal(Changed(-1), await stream.Next());

        var codes = await Task.WhenAll(Enumerable.Range(0, 20).Select(seq => Append(form.ShareToken, "x", seq)));
        Assert.All(codes, r => Assert.Equal(204, (int)r.StatusCode));

        var highest = -1;
        while (highest < 19) highest = Math.Max(highest, (await stream.Next())!.Value.Data.Seq!.Value);
        Assert.Equal(19, highest);
    }

    [Fact]
    public async Task A_resend_and_a_refused_batch_send_no_signal()
    {
        var form = await SeedForm();
        await Append(form.ShareToken, "first", 0);
        await using var stream = await StreamReader.Open(Anonymous, form.ShareToken);
        Assert.Equal(Changed(0), await stream.Next());

        Assert.Equal(204, (int)(await Append(form.ShareToken, "first", 0)).StatusCode);
        Assert.Equal(409, (int)(await Append(form.ShareToken, "second", 0, 1)).StatusCode);
        await Append(form.ShareToken, "third", 1);

        // Had either sent one, this would be seq 0.
        Assert.Equal(Changed(1), await stream.Next());
    }

    [Fact]
    public async Task A_submit_is_signalled_and_ends_the_stream()
    {
        var form = await SeedForm();
        await using var stream = await StreamReader.Open(Anonymous, form.ShareToken);
        Assert.Equal(Changed(-1), await stream.Next());

        var submit = await Anonymous.PatchAsJsonAsync($"{Public}/forms/by-token/{form.ShareToken}/submit", new { answers = new { q1 = "secret" } });
        Assert.Equal(200, (int)submit.StatusCode);

        Assert.Equal(Changed(null, submitted: true), await stream.Next());
        Assert.Null(await stream.Next());
    }

    [Fact]
    public async Task A_submitted_form_answers_204_so_the_browser_stops_reconnecting()
    {
        var form = await SeedForm(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        foreach (var client in new[] { Anonymous, Client })
            Assert.Equal(204, (int)(await client.GetAsync(StreamReader.Url(form.ShareToken))).StatusCode);
        Assert.Equal(0, Fx.Hosts.Form.Services.GetRequiredService<FormStreams>().Count(form.Id));
    }

    [Fact]
    public async Task A_full_form_answers_503_until_a_stream_closes()
    {
        var form = await SeedForm();
        await using var host = Host("Live:StreamsPerForm", "1");
        var client = host.CreateClient();
        var streams = host.Form.Services.GetRequiredService<FormStreams>();

        var first = await StreamReader.Open(client, form.ShareToken);
        await AssertProblem(await client.GetAsync(StreamReader.Url(form.ShareToken)), 503,
            "Too many people have this form open for live updates.");
        Assert.Equal(1, streams.Count(form.Id));

        await first.DisposeAsync();
        await Until(() => streams.Count(form.Id) == 0);
        await using var second = await StreamReader.Open(client, form.ShareToken);
        Assert.Equal(Changed(-1), await second.Next());
    }

    [Fact]
    public async Task A_quiet_stream_sends_pings()
    {
        var form = await SeedForm();
        await using var host = Host("Live:HeartbeatSeconds", "0.05");
        await using var stream = await StreamReader.Open(host.CreateClient(), form.ShareToken);

        Assert.Equal(Changed(-1), await stream.Next());
        Assert.Equal(("ping", new FormSignalDto(null, false)), await stream.Next());
    }

    [Fact]
    public async Task A_stopping_api_ends_its_streams()
    {
        var form = await SeedForm();
        await using var host = Host("Live:HeartbeatSeconds", "60");
        await using var stream = await StreamReader.Open(host.CreateClient(), form.ShareToken);
        Assert.Equal(Changed(-1), await stream.Next());

        host.Form.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        Assert.Null(await stream.Next());
    }

    // The SSE stream ends at the first submit, so a second one is watched in the process.
    [Fact]
    public async Task A_refused_submit_or_batch_publishes_no_signal()
    {
        var form = await SeedForm(submittedAt: DateTime.UtcNow);
        using var stream = Fx.Hosts.Form.Services.GetRequiredService<FormStreams>().Subscribe(PostgresFixture.TenantId, form.Id)!;

        var submit = await Anonymous.PatchAsJsonAsync($"{Public}/forms/by-token/{form.ShareToken}/submit", new { answers = new { q1 = "late" } });
        await AssertProblem(submit, 409, "This form was already submitted.");
        await AssertProblem(await Append(form.ShareToken, "late", 0), 409, "This form was already submitted.");

        Assert.Null(await stream.NextAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
    }

    [Fact]
    public async Task Signals_that_wait_are_merged_into_one()
    {
        var streams = Fx.Hosts.Form.Services.GetRequiredService<FormStreams>();
        var (tenant, id) = (Guid.NewGuid(), Guid.NewGuid());
        using var stream = streams.Subscribe(tenant, id)!;
        Task<FormSignal?> Next() => stream.NextAsync(TimeSpan.FromSeconds(5), CancellationToken.None);

        streams.Publish(new(tenant, id, 7));
        streams.Publish(new(tenant, id, 5));
        Assert.Equal(new FormSignal(tenant, id, 7), await Next());

        streams.Publish(new(tenant, id, null, Submitted: true));
        streams.Publish(new(tenant, id, 8));
        Assert.Equal(new FormSignal(tenant, id, null, Submitted: true), await Next());
        Assert.Null(await stream.NextAsync(TimeSpan.FromMilliseconds(20), CancellationToken.None));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(25);
        Assert.True(done());
    }
}
