using System.Net;
using System.Text;
using FormBuilder.Mobile.Core.Live;

namespace FormBuilder.Mobile.Tests;

public class FormSignalsTests
{
    private static HttpClient Client(HttpStatusCode status, string body = "") => new(new FakeHandler(_ =>
        new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") }))
    {
        BaseAddress = new Uri("https://forms.example.com"),
    };

    private static async Task<List<FormSignal>> All(HttpClient http)
    {
        var signals = new List<FormSignal>();
        await foreach (var s in FormSignals.ReadAsync(http, "/stream")) signals.Add(s);
        return signals;
    }

    [Fact]
    public async Task Reads_changed_signals_and_skips_pings()
    {
        var body = "event: changed\ndata: {\"seq\":4,\"submitted\":false}\n\n" +
                   "event: ping\ndata: {\"seq\":null,\"submitted\":false}\n\n" +
                   "event: changed\ndata: {\"seq\":7,\"submitted\":false}\n\n";
        Assert.Equal([new FormSignal(4, false), new FormSignal(7, false)], await All(Client(HttpStatusCode.OK, body)));
    }

    // Android's handler wraps the answer in a BufferedStream. Its ReadAsync holds back the end of an
    // event that did not fit the reader's buffer until more bytes arrive, up to 15 s later (a ping).
    [Fact]
    public async Task Gives_every_signal_at_once_also_over_a_buffered_stream()
    {
        var server = new System.IO.Pipelines.Pipe();
        var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new BufferedStream(server.Reader.AsStream())),
        })) { BaseAddress = new Uri("https://forms.example.com") };
        await using var signals = FormSignals.ReadAsync(http, "/stream").GetAsyncEnumerator();

        for (var seq = 0; seq < 200; seq++)
        {
            await server.Writer.WriteAsync(Encoding.UTF8.GetBytes($"event: changed\ndata: {{\"seq\":{seq},\"submitted\":false}}\n\n"));
            Assert.True(await signals.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)), $"signal {seq}");
            Assert.Equal(seq, signals.Current.Seq);
        }
    }

    [Fact]
    public async Task Stops_after_the_submit()
    {
        var body = "event: changed\ndata: {\"seq\":9,\"submitted\":true}\n\n" +
                   "event: changed\ndata: {\"seq\":10,\"submitted\":false}\n\n";
        Assert.Equal([new FormSignal(9, true)], await All(Client(HttpStatusCode.OK, body)));
    }

    [Fact]
    public async Task A_submitted_form_has_no_stream() =>
        Assert.Empty(await All(Client(HttpStatusCode.NoContent)));

    [Fact]
    public async Task An_error_answer_throws() =>
        await Assert.ThrowsAsync<HttpRequestException>(() => All(Client(HttpStatusCode.NotFound)));

    [Fact]
    public void The_path_names_tenant_and_token()
    {
        var tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var token = Guid.Parse("22222222-2222-2222-2222-222222222222");
        Assert.Equal($"/api/tenants/{tenant}/forms/by-token/{token}/commands/stream", FormSignals.StreamPath(tenant, token));
    }
}

public class FirstSignalTests
{
    private static HttpClient Client(HttpStatusCode status, string body = "") => new(new FakeHandler(_ =>
        new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "text/event-stream") }))
    {
        BaseAddress = new Uri("https://forms.example.com"),
    };

    [Fact]
    public async Task Gives_the_first_changed_signal() =>
        Assert.Equal(new FormSignal(2, false), await FormSignals.FirstAsync(Client(HttpStatusCode.OK,
            "event: ping\ndata: {\"seq\":null,\"submitted\":false}\n\nevent: changed\ndata: {\"seq\":2,\"submitted\":false}\n\n"), "/stream"));

    [Fact]
    public async Task Gives_null_when_the_form_is_submitted() =>
        Assert.Null(await FormSignals.FirstAsync(Client(HttpStatusCode.NoContent), "/stream"));
}
