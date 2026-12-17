using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RabbitMQ.Client;
using FormBuilder.AuthApi;
using FormBuilder.FormApi.Data;
using FormBuilder.FormApi.Messaging;

namespace FormBuilder.Tests;

// The owner's email about a submit: outbox, work queue, retries and dead letters.
public class OwnerEmailTests(PostgresFixture fx, RabbitMqFixture mq) : ApiTest(fx), IClassFixture<RabbitMqFixture>
{
    // Records instead of sending, and fails while Fail says so.
    private sealed class FakeMailer : IOwnerMailer
    {
        public ConcurrentQueue<(string To, string Link)> Sent { get; } = new();
        public Func<string, bool> Fail { get; set; } = _ => false;
        public int Attempts;

        public Task SendNoticeAsync(IReadOnlyCollection<AppUser> users, TenantNotice notice, CancellationToken ct)
        {
            Interlocked.Increment(ref Attempts);
            if (Fail(notice.Link)) throw new InvalidOperationException("The mail server is down.");
            foreach (var user in users) Sent.Enqueue((user.Email!, notice.Link));
            return Task.CompletedTask;
        }
    }

    private ApiHosts Instance(IOwnerMailer mailer, double sweepSeconds = 60) =>
        Fx.Hosts.WithWebHostBuilder(b => b
            .UseSetting("RABBITMQ_URL", mq.Url)
            .UseSetting("FRONTEND_URL", "https://forms.example/")
            .UseSetting("Email:RetryDelaySeconds", "0.05")
            .UseSetting("Outbox:SweepSeconds", sweepSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture))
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

    private static Task Connected<T>(ApiHosts instance) where T : RabbitMqService =>
        Until(() => (instance.Form.Services.GetService<T>() ?? instance.Auth.Services.GetRequiredService<T>()).Connected);

    private static Task StopWorker(ApiHosts instance) =>
        instance.Auth.Services.GetRequiredService<OwnerEmailWorker>().StopAsync(default);

    private async Task<Form> SeedForm() => await Seed(new Form { FormTypeId = (await Seed(NewType())).Id });

    private async Task<Guid> NewTenant(string email) => Guid.Parse((await OtherTenant(email)).Public.Split('/')[^1]);

    private async Task<Form> SeedForm(Guid tenant)
    {
        var type = NewType();
        type.TenantId = tenant;
        await Seed(type);
        var form = new Form { FormTypeId = type.Id };
        await using var db = Db(tenant);
        db.Add(form);
        await db.SaveChangesAsync();
        return form;
    }

    // What an instance leaves when it stops between a submit and the publish.
    private async Task<Guid> LeaveBehind(Guid tenant, Form form, DateTime? publishedAt = null)
    {
        var row = new OutboxMessage
        {
            Id = Guid.NewGuid(), Type = Topology.NotifyKey, CreatedAt = publishedAt ?? DateTime.UtcNow, PublishedAt = publishedAt,
            PayloadJson = Notice(tenant, Link(form)),
        };
        await using var db = Db(tenant);
        db.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    }

    private async Task<bool> Published(Guid tenant, Guid row)
    {
        await using var db = Db(tenant);
        return await db.OutboxMessages.AnyAsync(x => x.Id == row && x.PublishedAt != null);
    }

    private static string Notice(Guid tenant, string link) =>
        $$"""{"tenantId": "{{tenant}}", "subject": "A form was submitted", "text": "Someone submitted one of your forms. Open the results:", "link": "{{link}}"}""";

    private static string Link(Form form) => $"https://forms.example/forms/{form.Id}/results";

    private static async Task Submit(HttpClient client, Form form, int status = 200, Guid? tenant = null) =>
        Assert.Equal(status, (int)(await client.PatchAsJsonAsync(
            $"/api/tenants/{tenant ?? PostgresFixture.TenantId}/forms/by-token/{form.ShareToken}/submit", new { answers = new { q1 = "secret" } })).StatusCode);

    private async Task<List<OutboxMessage>> Outbox()
    {
        await using var db = Db();
        return await db.OutboxMessages.AsNoTracking().OrderBy(x => x.CreatedAt).ToListAsync();
    }

    private async Task<bool> Processed(Guid messageId)
    {
        await using var db = AuthDb();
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
        Assert.Equal("tenant.notify", row.Type);
        Assert.True(JsonEquals(row.PayloadJson, Notice(PostgresFixture.TenantId, Link(form))));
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

    // AuthApi has the addresses. While it is stopped, the message waits in the queue (issue #23).
    [Fact]
    public async Task A_submit_while_AuthApi_is_stopped_is_emailed_when_it_is_back()
    {
        var mailer = new FakeMailer();
        // The queue arguments must match those of Instance, or the broker refuses the queue.
        await using var forms = Fx.Hosts.WithForm(b => b
            .UseSetting("RABBITMQ_URL", mq.Url)
            .UseSetting("FRONTEND_URL", "https://forms.example/")
            .UseSetting("Email:RetryDelaySeconds", "0.05"));
        forms.AuthStopped = true;
        await Connected<OutboxDispatcher>(forms);
        var form = await SeedForm();

        await Submit(forms.CreateClient(), form);
        await Until(async () => (await Outbox()).Single().PublishedAt is not null);
        Assert.Empty(mailer.Sent);

        await using var back = Instance(mailer);
        await Connected<OwnerEmailWorker>(back);
        await Until(() => !mailer.Sent.IsEmpty);
        Assert.Equal([(PostgresFixture.OwnerEmail, Link(form))], mailer.Sent);
    }

    [Fact]
    public async Task Without_a_broker_a_submit_writes_no_outbox_row()
    {
        await Submit(Anonymous, await SeedForm());
        Assert.Empty(await Outbox());
    }

    [Fact]
    public async Task A_notice_for_a_tenant_without_users_sends_nothing_and_does_not_come_back()
    {
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var last = await SeedForm();
        var client = api.CreateClient();
        await Connected<OwnerEmailWorker>(api);

        var nobody = Guid.NewGuid();
        await PublishRaw(Notice(Guid.NewGuid(), "https://forms.example/nobody"), nobody.ToString());
        await Submit(client, last);

        await Until(() => !mailer.Sent.IsEmpty);
        await Until(() => Processed(nobody));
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
    [InlineData("""{"subject": "s", "text": "t", "link": "https://x"}""", "9b1f8a52-53c0-4b43-9a55-3f5a5f0f7f05")]
    [InlineData("""{"tenantId": "0b0e0000-0000-7000-8000-000000000002"}""", "9b1f8a52-53c0-4b43-9a55-3f5a5f0f7f06")]
    [InlineData("""{"tenantId": "0b0e0000-0000-7000-8000-000000000002", "subject": "s", "text": "t", "link": "https://x"}""", null)]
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
        public Task SendNoticeAsync(IReadOnlyCollection<AppUser> users, TenantNotice notice, CancellationToken ct)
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

    [Fact]
    public async Task Submits_in_two_tenants_on_two_instances_email_the_users_of_each_once()
    {
        var other = await NewTenant("other@example.com");
        var mailer = new FakeMailer();
        await using var first = Instance(mailer);
        await using var second = Instance(mailer);
        var clients = new[] { first.CreateClient(), second.CreateClient() };
        await Connected<OutboxDispatcher>(first);
        await Connected<OutboxDispatcher>(second);
        var expected = new List<(string To, string Link)>();

        for (var i = 0; i < 10; i++)
        {
            var (mine, theirs) = (await SeedForm(), await SeedForm(other));
            await Submit(clients[i % 2], mine);
            await Submit(clients[i % 2], theirs, tenant: other);
            expected.AddRange([(PostgresFixture.OwnerEmail, Link(mine)), ("other@example.com", Link(theirs))]);
        }

        await Until(() => mailer.Sent.Count >= expected.Count);
        await Until(async () => await Waiting() == 0);
        Assert.Equal(expected.Order(), mailer.Sent.Order());
    }

    [Fact]
    public async Task The_sweep_publishes_what_a_stopped_instance_left_behind_in_any_tenant()
    {
        var other = await NewTenant("other@example.com");
        var mailer = new FakeMailer();
        await using var api = Instance(mailer, sweepSeconds: 0.2);
        api.CreateClient();
        await Connected<OutboxDispatcher>(api);

        // After the start, and nothing wakes the dispatcher.
        var (mine, theirs) = (await SeedForm(), await SeedForm(other));
        await LeaveBehind(PostgresFixture.TenantId, mine);
        await LeaveBehind(other, theirs);

        await Until(() => mailer.Sent.Count >= 2);
        Assert.Equal(new[] { (PostgresFixture.OwnerEmail, Link(mine)), ("other@example.com", Link(theirs)) }.Order(), mailer.Sent.Order());
    }

    [Fact]
    public async Task A_submit_wakes_the_dispatcher_for_its_own_tenant_only()
    {
        var other = await NewTenant("other@example.com");
        var (mine, theirs) = (await SeedForm(), await SeedForm(other));
        var first = await LeaveBehind(other, theirs);
        var mailer = new FakeMailer();
        await using var api = Instance(mailer);
        var client = api.CreateClient();
        // The sweep at the start has been there, and the next one is a minute away.
        await Until(() => Published(other, first));

        var second = await LeaveBehind(other, theirs);
        await Submit(client, mine);

        await Until(() => mailer.Sent.Any(x => x.Link == Link(mine)));
        Assert.False(await Published(other, second));
    }

    [Fact]
    public async Task A_database_that_is_down_delays_only_its_own_tenant()
    {
        var other = await NewTenant("other@example.com");
        var (mine, theirs) = (await SeedForm(), await SeedForm(other));
        await LeaveBehind(other, theirs);
        var mailer = new FakeMailer();
        var name = Database.TenantName(other);
        await Sql($"ALTER DATABASE {name} ALLOW_CONNECTIONS false");
        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var api = Instance(mailer, sweepSeconds: 0.2);
            var client = api.CreateClient();

            await Submit(client, mine);
            await Until(() => !mailer.Sent.IsEmpty);
            // Found by a later sweep, so the failure did not end them.
            var late = await SeedForm();
            await LeaveBehind(PostgresFixture.TenantId, late);
            await Until(() => mailer.Sent.Count == 2);
            Assert.Equal([Link(mine), Link(late)], mailer.Sent.Select(x => x.Link));
            // It goes on, instead of starting again on a new connection after each failure.
            Assert.True(api.Form.Services.GetRequiredService<OutboxDispatcher>().Connected);

            await Sql($"ALTER DATABASE {name} ALLOW_CONNECTIONS true");
            await Until(() => mailer.Sent.Count == 3);
            Assert.Equal(("other@example.com", Link(theirs)), mailer.Sent.Last());
        }
        finally
        {
            await Sql($"ALTER DATABASE {name} ALLOW_CONNECTIONS true");
        }
    }

    [Fact]
    public async Task A_database_that_does_not_answer_gives_way_to_the_others()
    {
        var other = await NewTenant("other@example.com");
        var (mine, theirs) = (await SeedForm(), await SeedForm(other));
        await LeaveBehind(other, theirs);
        var mailer = new FakeMailer();
        // Like a migration or a restore that holds the table.
        await using var db = Db(other);
        var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE outbox_messages IN ACCESS EXCLUSIVE MODE");
        await using var api = Instance(mailer, sweepSeconds: 0.2);

        await Submit(api.CreateClient(), mine);
        await Until(() => !mailer.Sent.IsEmpty);
        Assert.Equal([Link(mine)], mailer.Sent.Select(x => x.Link));

        await tx.RollbackAsync();
        await Until(() => mailer.Sent.Count == 2);
        Assert.Equal(("other@example.com", Link(theirs)), mailer.Sent.Last());
    }

    private async Task Sql(string sql)
    {
        await using var db = Catalog();
        await db.Database.ExecuteSqlRawAsync(sql);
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
    public async Task Published_and_processed_rows_of_every_tenant_go_after_seven_days_and_waiting_ones_stay()
    {
        var other = await NewTenant("other@example.com");
        var old = DateTime.UtcNow - OutboxDispatcher.KeepPublished - TimeSpan.FromMinutes(1);
        var (gone, kept) = (Guid.NewGuid(), Guid.NewGuid());
        await Seed(new OutboxMessage { Id = gone, Type = Topology.NotifyKey, CreatedAt = old, PublishedAt = old });
        await Seed(new OutboxMessage { Id = kept, Type = Topology.NotifyKey, CreatedAt = old, PublishedAt = DateTime.UtcNow });
        var theirs = await LeaveBehind(other, await SeedForm(other), publishedAt: old);
        await using (var catalog = AuthDb())
        {
            catalog.Add(new ProcessedMessage { MessageId = gone, ProcessedAt = old });
            catalog.Add(new ProcessedMessage { MessageId = kept, ProcessedAt = DateTime.UtcNow });
            await catalog.SaveChangesAsync();
        }

        await using var api = Instance(new FakeMailer());
        api.CreateClient();

        await Until(async () => !(await Outbox()).Any(x => x.Id == gone) && !await Processed(gone) && !await Published(other, theirs));
        Assert.Equal(kept, Assert.Single(await Outbox()).Id);
        Assert.True(await Processed(kept));
    }

    [Fact]
    public async Task The_development_mailbox_gets_the_link()
    {
        await using var api = Fx.Hosts.WithWebHostBuilder(b => b.UseSetting("RABBITMQ_URL", mq.Url)
            .UseSetting("Email:RetryDelaySeconds", "0.05"));
        var form = await SeedForm();
        var client = api.CreateClient();
        Assert.True((bool?)(await Body(await client.GetAsync("/api/dev/broker")))["enabled"]);
        Assert.False((bool?)(await Body(await Anonymous.GetAsync("/api/dev/broker")))["enabled"]);

        await Submit(client, form);

        var url = $"/api/auth/dev/mailbox/{PostgresFixture.OwnerEmail}";
        await Until(async () => (int)(await client.GetAsync(url)).StatusCode == 200);
        var mail = await Body(await client.GetAsync(url));
        Assert.Equal(("A form was submitted", $"http://localhost:4200/forms/{form.Id}/results"),
            ((string?)mail["kind"], (string?)mail["secret"]));
    }
}
