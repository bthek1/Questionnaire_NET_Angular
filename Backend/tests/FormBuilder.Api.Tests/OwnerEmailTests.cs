using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;
using FormBuilder.Api.Messaging;

namespace FormBuilder.Api.Tests;

// The owner's email about a submit: outbox, work queue, retries and dead letters.
public class OwnerEmailTests(PostgresFixture fx, RabbitMqFixture mq) : ApiTest(fx), IClassFixture<RabbitMqFixture>
{
    // Records instead of sending, and fails while Fail says so.
    private sealed class FakeMailer : IOwnerMailer
    {
        public ConcurrentQueue<(string To, string Link)> Sent { get; } = new();
        public Func<string, bool> Fail { get; set; } = _ => false;
        public int Attempts;

        public Task SendFormSubmittedAsync(IReadOnlyCollection<AppUser> users, string resultsLink, CancellationToken ct)
        {
            Interlocked.Increment(ref Attempts);
            if (Fail(resultsLink)) throw new InvalidOperationException("The mail server is down.");
            foreach (var user in users) Sent.Enqueue((user.Email!, resultsLink));
            return Task.CompletedTask;
        }
    }

    private WebApplicationFactory<Program> Instance(IOwnerMailer mailer) =>
        Fx.Factory.WithWebHostBuilder(b => b
            .UseSetting("RABBITMQ_URL", mq.Url)
            .UseSetting("FRONTEND_URL", "https://forms.example/")
            .UseSetting("Email:RetryDelaySeconds", "0.05")
            .ConfigureTestServices(s => s.AddSingleton(mailer)));

    private static async Task Until(Func<Task<bool>> done)
    {
        // Once per round and no more: some checks take a message off a queue.
        for (var i = 0; i < 600; i++)
        {
            if (await done()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Still waiting after 30 s.");
    }

    private static Task Until(Func<bool> done) => Until(() => Task.FromResult(done()));

    private static Task Connected<T>(WebApplicationFactory<Program> instance) where T : RabbitMqService =>
        Until(() => instance.Services.GetRequiredService<T>().Connected);

    private static Task StopWorker(WebApplicationFactory<Program> instance) =>
        instance.Services.GetRequiredService<OwnerEmailWorker>().StopAsync(default);

    private async Task<Form> SeedForm() => await Seed(new Form { FormTypeId = (await Seed(NewType())).Id });

    private static string Link(Form form) => $"https://forms.example/forms/{form.Id}/results";

    private static async Task Submit(HttpClient client, Form form, int status = 200) =>
        Assert.Equal(status, (int)(await client.PatchAsJsonAsync(
            $"{Public}/forms/by-token/{form.ShareToken}/submit", new { answers = new { q1 = "secret" } })).StatusCode);

    private async Task<List<OutboxMessage>> Outbox()
    {
        await using var db = Db();
        return await db.OutboxMessages.AsNoTracking().OrderBy(x => x.CreatedAt).ToListAsync();
    }

    private async Task<bool> Processed(Guid messageId)
    {
        await using var db = Catalog();
        return await db.ProcessedMessages.AnyAsync(x => x.MessageId == messageId);
    }

    private async Task<T> OnBroker<T>(Func<IChannel, Task<T>> act)
    {
        await using var connection = await new ConnectionFactory { Uri = new Uri(mq.Url) }.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        return await act(channel);
    }

    private Task PublishRaw(string body, string? messageId) => OnBroker(async channel =>
    {
        await channel.BasicPublishAsync("", Topology.OwnerEmailQueue, mandatory: true,
            new BasicProperties { MessageId = messageId }, Encoding.UTF8.GetBytes(body));
        return true;
    });

    private Task<string?> TakeDead() => OnBroker(async channel =>
    {
        var message = await channel.BasicGetAsync(Topology.DeadQueue, autoAck: true);
        return message is null ? null : Encoding.UTF8.GetString(message.Body.Span);
    });

    private Task<uint> Waiting() => OnBroker(channel => channel.MessageCountAsync(Topology.OwnerEmailQueue));

    [Fact]
    public async Task A_submit_emails_the_owner_one_link_without_answers()
    {
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var form = await SeedForm();
        var client = api.CreateClient();

        await Submit(client, form);
        await Submit(client, form, 409);

        await Until(() => !mailer.Sent.IsEmpty);
        Assert.Equal([(PostgresFixture.OwnerEmail, Link(form))], mailer.Sent);
        await Until(async () => (await Outbox()).All(x => x.PublishedAt is not null));
        // One row: the refused submit wrote none.
        var row = Assert.Single(await Outbox());
        Assert.Equal("form.submitted", row.Type);
        Assert.True(JsonEquals(row.PayloadJson, $$"""{"tenantId": "{{PostgresFixture.TenantId}}", "formId": "{{form.Id}}", "seq": null, "submitted": true}"""));
    }

    [Fact]
    public async Task A_submit_emails_every_user_of_the_tenant_once_and_nobody_else()
    {
        await ColleagueClient();
        await SignedInClient("other@example.com");
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var (form, last) = (await SeedForm(), await SeedForm());
        var client = api.CreateClient();

        await Submit(client, form);
        await Until(async () => (await Outbox()) is [{ PublishedAt: not null } row] && await Processed(row.Id));
        // The broker delivers the same message again, then another form's.
        var sent = Assert.Single(await Outbox());
        await PublishRaw(sent.PayloadJson, sent.Id.ToString());
        await Submit(client, last);

        await Until(() => mailer.Sent.Count(x => x.Link == Link(last)) == 2);
        Assert.Equal([ColleagueEmail, PostgresFixture.OwnerEmail], mailer.Sent.Where(x => x.Link == Link(form)).Select(x => x.To).Order());
        Assert.DoesNotContain(mailer.Sent, x => x.To == "other@example.com");
    }

    [Fact]
    public async Task Without_a_broker_a_submit_writes_no_outbox_row()
    {
        await Submit(Anonymous, await SeedForm());
        Assert.Empty(await Outbox());
    }

    [Fact]
    public async Task A_deleted_form_and_a_type_without_an_owner_send_nothing()
    {
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var (ownerless, last) = (await SeedForm(), await SeedForm());
        // The database of a tenant has no types without one.
        if (!PostgresFixture.Split)
            await using (var db = Fx.NewDb())
                await db.FormTypes.Where(x => x.Id == ownerless.FormTypeId).ExecuteUpdateAsync(x => x.SetProperty(t => t.TenantId, (Guid?)null));
        var client = api.CreateClient();
        await Connected<OwnerEmailWorker>(api);

        var deleted = Guid.NewGuid();
        await PublishRaw($$"""{"tenantId": "{{PostgresFixture.TenantId}}", "formId": "{{Guid.NewGuid()}}"}""", deleted.ToString());
        await PublishRaw($$"""{"formId": "{{ownerless.Id}}"}""", Guid.NewGuid().ToString());
        await Submit(client, last);

        await Until(() => !mailer.Sent.IsEmpty);
        await Until(() => Processed(deleted));
        Assert.Equal([Link(last)], mailer.Sent.Select(x => x.Link));
    }

    [Fact]
    public async Task A_message_that_comes_twice_sends_one_email()
    {
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var (form, last) = (await SeedForm(), await SeedForm());
        var client = api.CreateClient();
        await Submit(client, form);
        await Until(() => mailer.Sent.Count == 1);

        // What a crash between the confirm and the commit of the dispatcher leaves.
        await using (var db = Db())
            await db.OutboxMessages.ExecuteUpdateAsync(x => x.SetProperty(m => m.PublishedAt, (DateTime?)null));
        await Submit(client, last);

        await Until(() => mailer.Sent.Count == 2);
        await Until(async () => (await Outbox()).All(x => x.PublishedAt is not null) && await Waiting() == 0);
        Assert.Equal([Link(form), Link(last)], mailer.Sent.Select(x => x.Link));
    }

    [Fact]
    public async Task A_failed_email_is_tried_again_and_does_not_count_as_sent()
    {
        var mailer = new FakeMailer();
        mailer.Fail = _ => mailer.Attempts < 3;
        await using var api = Instance(mailer);
        var form = await SeedForm();

        await Submit(api.CreateClient(), form);

        await Until(() => !mailer.Sent.IsEmpty);
        Assert.Equal((3, Link(form)), (mailer.Attempts, mailer.Sent.Single().Link));
    }

    [Fact]
    public async Task Five_failures_end_in_the_dead_letter_queue_and_others_still_go_out()
    {
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var (bad, good) = (await SeedForm(), await SeedForm());
        mailer.Fail = link => link == Link(bad);
        var client = api.CreateClient();

        await Submit(client, bad);
        string? dead = null;
        await Until(async () => (dead = await TakeDead()) is not null);
        Assert.Contains(bad.Id.ToString(), dead);
        Assert.Equal(Topology.MaxAttempts, mailer.Attempts);

        await Submit(client, good);
        await Until(() => !mailer.Sent.IsEmpty);
        Assert.Equal([Link(good)], mailer.Sent.Select(x => x.Link));
    }

    [Theory]
    [InlineData("not json", "9b1f8a52-53c0-4b43-9a55-3f5a5f0f7f01")]
    [InlineData("null", "9b1f8a52-53c0-4b43-9a55-3f5a5f0f7f02")]
    [InlineData("{}", "9b1f8a52-53c0-4b43-9a55-3f5a5f0f7f03")]
    [InlineData("""{"formId": "9b1f8a52-53c0-4b43-9a55-3f5a5f0f7f04"}""", null)]
    public async Task An_unreadable_message_goes_straight_to_the_dead_letter_queue(string body, string? messageId)
    {
        await using var api = Instance(new FakeMailer());
        await Connected<OwnerEmailWorker>(api);

        await PublishRaw(body, messageId);

        string? dead = null;
        await Until(async () => (dead = await TakeDead()) is not null);
        Assert.Equal(body, dead);
    }

    [Fact]
    public async Task A_worker_that_stops_before_its_ack_gives_the_message_back()
    {
        var started = new TaskCompletionSource();
        await using var stuck = Instance(new HangingMailer(started));
        var form = await SeedForm();
        await Submit(stuck.CreateClient(), form);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await StopWorker(stuck);

        var mailer = new FakeMailer();
        await using var other = Instance(mailer);
        await Connected<OwnerEmailWorker>(other);

        await Until(() => !mailer.Sent.IsEmpty);
        Assert.Equal([Link(form)], mailer.Sent.Select(x => x.Link));
    }

    private sealed class HangingMailer(TaskCompletionSource started) : IOwnerMailer
    {
        public Task SendFormSubmittedAsync(IReadOnlyCollection<AppUser> users, string resultsLink, CancellationToken ct)
        {
            started.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }
    }

    [Fact]
    public async Task Two_workers_share_the_queue()
    {
        var (a, b) = (new FakeMailer(), new FakeMailer());
        await using var first = Instance(a);
        await using var second = Instance(b);
        var client = first.CreateClient();
        second.CreateClient();
        await Connected<OwnerEmailWorker>(first);
        await Connected<OwnerEmailWorker>(second);

        var forms = new List<Form>();
        for (var i = 0; i < 20; i++) forms.Add(await SeedForm());
        foreach (var form in forms) await Submit(client, form);

        await Until(() => a.Sent.Count + b.Sent.Count >= 20);
        Assert.NotEmpty(a.Sent);
        Assert.NotEmpty(b.Sent);
        Assert.Equal(forms.Select(Link).Order(), a.Sent.Concat(b.Sent).Select(x => x.Link).Order());
    }

    // The target of issue #20: the broker stops, and one API with its worker goes away for good.
    [Fact]
    public async Task A_hundred_submits_through_a_crash_give_a_hundred_emails()
    {
        var mailer = new FakeMailer();
        var forms = new List<Form>();
        for (var i = 0; i < 100; i++) forms.Add(await SeedForm());
        await using var survivor = Instance(mailer);
        var client = survivor.CreateClient();
        await Connected<OutboxDispatcher>(survivor);

        await using (var crashing = Instance(mailer))
        {
            var other = crashing.CreateClient();
            await Connected<OutboxDispatcher>(crashing);
            foreach (var form in forms[..30]) await Submit(other, form);
            await StopWorker(survivor);
            await mq.StopBroker();
            foreach (var form in forms[30..60]) await Submit(other, form);
        }
        try
        {
            foreach (var form in forms[60..80]) await Submit(client, form);
            Assert.Contains(await Outbox(), x => x.PublishedAt is null);
        }
        finally
        {
            await mq.StartBroker();
        }
        foreach (var form in forms[80..]) await Submit(client, form);
        await using var replacement = Instance(mailer);
        replacement.CreateClient();

        await Until(() => mailer.Sent.Select(x => x.Link).Distinct().Count() == 100);
        await Until(async () => (await Outbox()).All(x => x.PublishedAt is not null) && await Waiting() == 0);
        Assert.Equal(forms.Select(Link).Order(), mailer.Sent.Select(x => x.Link).Order());
        Assert.Null(await TakeDead());
    }

    [Fact]
    public async Task Published_and_processed_rows_go_after_seven_days_and_waiting_ones_stay()
    {
        var old = DateTime.UtcNow - OutboxDispatcher.KeepPublished - TimeSpan.FromMinutes(1);
        var (gone, kept) = (Guid.NewGuid(), Guid.NewGuid());
        await Seed(new OutboxMessage { Id = gone, Type = Topology.SubmittedKey, CreatedAt = old, PublishedAt = old });
        await Seed(new OutboxMessage { Id = kept, Type = Topology.SubmittedKey, CreatedAt = old, PublishedAt = DateTime.UtcNow });
        await using (var catalog = Catalog())
        {
            catalog.Add(new ProcessedMessage { MessageId = gone, ProcessedAt = old });
            catalog.Add(new ProcessedMessage { MessageId = kept, ProcessedAt = DateTime.UtcNow });
            await catalog.SaveChangesAsync();
        }

        await using var api = Instance(new FakeMailer());
        api.CreateClient();

        await Until(async () => !(await Outbox()).Any(x => x.Id == gone) && !await Processed(gone));
        Assert.Equal(kept, Assert.Single(await Outbox()).Id);
        Assert.True(await Processed(kept));
    }

    [Fact]
    public async Task The_development_mailbox_gets_the_link()
    {
        await using var api = Fx.Factory.WithWebHostBuilder(b => b.UseSetting("RABBITMQ_URL", mq.Url)
            .UseSetting("Email:RetryDelaySeconds", "0.05"));
        var form = await SeedForm();
        var client = api.CreateClient();
        Assert.True((bool?)(await Body(await client.GetAsync("/api/dev/broker")))["enabled"]);
        Assert.False((bool?)(await Body(await Anonymous.GetAsync("/api/dev/broker")))["enabled"]);

        await Submit(client, form);

        var url = $"/api/dev/mailbox/{PostgresFixture.OwnerEmail}";
        await Until(async () => (int)(await client.GetAsync(url)).StatusCode == 200);
        var mail = await Body(await client.GetAsync(url));
        Assert.Equal(("Form submitted", $"http://localhost:4200/forms/{form.Id}/results"),
            ((string?)mail["kind"], (string?)mail["secret"]));
    }
}
