using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using FormBuilder.FormApi.Auth;
using FormBuilder.FormApi.Data;

namespace FormBuilder.Tests;

public sealed class MailpitFixture : IAsyncLifetime
{
    private readonly IContainer _container = new ContainerBuilder("axllent/mailpit:v1.30")
        .WithPortBinding(1025, true).WithPortBinding(8025, true)
        // Refuses every address that starts with an x, as a real server does for an unknown user.
        .WithEnvironment("MP_SMTP_ALLOWED_RECIPIENTS", "^[^x]")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/readyz")))
        .Build();

    public string SmtpUrl => $"smtp://{_container.Hostname}:{_container.GetMappedPublicPort(1025)}";
    public HttpClient Api => new() { BaseAddress = new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(8025)}/api/v1/") };

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

public class SmtpEmailTests(PostgresFixture fx, MailpitFixture mailpit) : ApiTest(fx), IClassFixture<MailpitFixture>
{
    private WebApplicationFactory<Program> Instance(string url) => Fx.Factory.WithWebHostBuilder(b => b.UseSetting("SMTP_URL", url));

    private static TenantNotice Notice(string link) => new(Guid.NewGuid(), "A form was submitted", "Open the results:", link);

    private async Task<(string From, string Subject, string Text)> MailTo(string email)
    {
        using var api = mailpit.Api;
        var found = await api.GetFromJsonAsync<JsonNode>($"search?query=to:{email}");
        var id = (string)Assert.Single(found!["messages"]!.AsArray())!["ID"]!;
        var mail = (await api.GetFromJsonAsync<JsonNode>($"message/{id}"))!;
        return ((string)mail["From"]!["Address"]!, (string)mail["Subject"]!, ((string)mail["Text"]!).ReplaceLineEndings("\n").Trim());
    }

    [Fact]
    public async Task Registering_sends_a_confirmation_link_that_works()
    {
        await using var api = Instance(mailpit.SmtpUrl);
        var client = api.CreateClient();

        Assert.Equal(200, (int)(await Register(client, "confirm@example.com")).StatusCode);

        var mail = await MailTo("confirm@example.com");
        Assert.Equal(("form-builder@localhost", "Confirm your email address"), (mail.From, mail.Subject));
        var link = new Uri(mail.Text.Split('\n')[^1]);
        Assert.Equal(200, (int)(await client.GetAsync(link.PathAndQuery)).StatusCode);
        // The e2e suite still finds it here.
        var box = await Body(await client.GetAsync("/api/auth/dev/mailbox/confirm@example.com"));
        Assert.Equal(link.ToString(), new Uri((string)box["secret"]!).ToString());
    }

    [Fact]
    public async Task Reset_and_owner_emails_hold_their_code_or_link()
    {
        await using var api = Instance(mailpit.SmtpUrl);
        using var scope = api.Services.CreateScope();
        var sender = ActivatorUtilities.CreateInstance<SmtpEmailSender>(scope.ServiceProvider);

        await sender.SendPasswordResetCodeAsync(new AppUser(), "code@example.com", "abc123");
        await sender.SendPasswordResetLinkAsync(new AppUser(), "link@example.com", "https://x/?a=1&amp;b=2");
        await scope.ServiceProvider.GetRequiredService<IOwnerMailer>()
            .SendNoticeAsync([new AppUser { Email = "owner-mail@example.com" }, new AppUser { Email = "colleague-mail@example.com" }], Notice("https://x/forms/1/results"), default);

        Assert.EndsWith("\n\nabc123", (await MailTo("code@example.com")).Text);
        Assert.EndsWith("\n\nhttps://x/?a=1&b=2", (await MailTo("link@example.com")).Text);
        var owner = await MailTo("owner-mail@example.com");
        Assert.Equal("A form was submitted", owner.Subject);
        Assert.Equal("Open the results:\n\nhttps://x/forms/1/results", owner.Text);
        Assert.Equal(owner.Text, (await MailTo("colleague-mail@example.com")).Text);
    }

    [Fact]
    public async Task With_the_mail_server_down_registering_works_and_the_owner_email_fails_for_a_retry()
    {
        await using var api = Instance("smtp://localhost:1");

        Assert.Equal(200, (int)(await Register(api.CreateClient(), "down@example.com")).StatusCode);

        using var scope = api.Services.CreateScope();
        await Assert.ThrowsAsync<System.Net.Mail.SmtpException>(() => scope.ServiceProvider.GetRequiredService<IOwnerMailer>()
            .SendNoticeAsync([new AppUser { Email = "down@example.com" }], Notice("https://x"), default));
    }

    // Throwing would make the worker send the email again to those who have it.
    [Fact]
    public async Task One_refused_address_does_not_fail_the_email_of_the_others()
    {
        await using var api = Instance(mailpit.SmtpUrl);
        using var scope = api.Services.CreateScope();
        var mailer = scope.ServiceProvider.GetRequiredService<IOwnerMailer>();
        AppUser[] gone = [new() { Email = "x-gone@example.com" }, new() { Email = "x-left@example.com" }];

        await mailer.SendNoticeAsync([gone[0], new AppUser { Email = "stays1@example.com" }], Notice("https://x"), default);
        await mailer.SendNoticeAsync([.. gone, new AppUser { Email = "stays2@example.com" }], Notice("https://x"), default);

        await MailTo("stays1@example.com");
        await MailTo("stays2@example.com");
        // Nobody got it: the worker must see the failure.
        await Assert.ThrowsAnyAsync<System.Net.Mail.SmtpException>(() => mailer.SendNoticeAsync(gone, Notice("https://x"), default));
        await Assert.ThrowsAnyAsync<System.Net.Mail.SmtpException>(() => mailer.SendNoticeAsync([gone[0]], Notice("https://x"), default));
    }
}
