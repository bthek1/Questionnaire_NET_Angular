using System.Collections.Concurrent;
using System.Net;
using FormBuilder.Api.Messaging;

namespace FormBuilder.Api.Auth;

public record DevMailDto(string Kind, string Secret);

// Development only: the latest message the API sent, or would have sent, to each
// address, so the e2e suite can follow a reset or confirmation without a mail server.
// Mapped only when the environment is Development and Auth:DevMailbox is true.
public sealed class DevMailbox
{
    public const string Setting = "Auth:DevMailbox";

    private readonly ConcurrentDictionary<string, DevMailDto> _latest = new(StringComparer.OrdinalIgnoreCase);

    // Identity HTML-encodes links for an email body (& becomes &amp;); store one that works.
    public void Put(string email, string kind, string secret) =>
        _latest[email] = new DevMailDto(kind, WebUtility.HtmlDecode(secret));

    public DevMailDto? Latest(string email) => _latest.GetValueOrDefault(email);

    public static bool Enabled(IHostEnvironment env, IConfiguration config) =>
        env.IsDevelopment() && config.GetValue<bool>(Setting);

    public static void MapDevMailbox(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/dev/mailbox/{email}", (string email, DevMailbox mailbox) =>
            mailbox.Latest(email) is { } mail ? Results.Ok(mail) : Results.NotFound())
            .AllowAnonymous()
            .ExcludeFromDescription();
        // The owner's email about a submit needs a broker; the e2e suite skips that test without one.
        app.MapGet("/api/dev/broker", (Outbox outbox) => Results.Ok(new { outbox.Enabled }))
            .AllowAnonymous()
            .ExcludeFromDescription();
    }
}
