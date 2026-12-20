using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace FormBuilder.AuthApi;

public record DevMailDto(string Kind, string Secret);

// Development only: the latest message the API sent, or would have sent, to each
// address, so the e2e suite can follow a reset or confirmation without a mail server.
// Mapped only when the environment is Development and Auth:DevMailbox is true (Program.cs).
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

}

[ApiController]
[Route("api/auth/dev/mailbox")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class DevMailboxController : ControllerBase
{
    [HttpGet("{email}")]
    public Results<Ok<DevMailDto>, NotFound> Get(string email, DevMailbox mailbox) =>
        mailbox.Latest(email) is { } mail ? TypedResults.Ok(mail) : TypedResults.NotFound();
}
