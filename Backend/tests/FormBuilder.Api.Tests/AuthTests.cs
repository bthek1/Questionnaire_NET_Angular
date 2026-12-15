using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Tests;

public class AuthTests(PostgresFixture fx) : ApiTest(fx)
{
    private const string Email = "owner@example.com";

    [Fact]
    public async Task Login_sets_a_strict_http_only_cookie_and_me_returns_the_user()
    {
        Assert.Equal(200, (int)(await Register(Anonymous, Email)).StatusCode);

        var login = await LogIn(Anonymous, Email);

        Assert.Equal(200, (int)login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var me = await Anonymous.GetAsync("/api/auth/me");
        Assert.Equal(200, (int)me.StatusCode);
        var body = await Body(me);
        Assert.Equal(Email, (string?)body["email"]);
        Assert.Equal(Email, (string?)body["tenantName"]);
        Assert.NotEqual(Guid.Empty, (Guid)body["tenantId"]!);
        await using var db = Catalog();
        Assert.Equal((await db.Users.SingleAsync(u => u.Email == Email)).Id, (Guid?)body["id"]);
    }

    [Fact]
    public async Task Me_without_a_session_is_401()
    {
        var r = await Anonymous.GetAsync("/api/auth/me");
        Assert.Equal(401, (int)r.StatusCode);
    }

    [Fact]
    public async Task Me_for_a_deleted_user_is_401()
    {
        var client = await SignedInClient(Email);
        await using (var db = Catalog()) await db.Users.Where(u => u.Email == Email).ExecuteDeleteAsync();

        Assert.Equal(401, (int)(await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var client = await SignedInClient(Email);

        Assert.Equal(204, (int)(await client.PostAsync("/api/auth/logout", null)).StatusCode);

        Assert.Equal(401, (int)(await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_without_a_session_is_401()
    {
        Assert.Equal(401, (int)(await Anonymous.PostAsync("/api/auth/logout", null)).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_401_and_sets_no_cookie()
    {
        await Register(Anonymous, Email);

        var r = await LogIn(Anonymous, Email, "not the right password");

        await AssertProblem(r, 401, "Failed");
        Assert.False(r.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Five_failed_logins_lock_the_account()
    {
        await Register(Anonymous, Email);
        for (var i = 0; i < 5; i++) await LogIn(Anonymous, Email, "not the right password");

        await AssertProblem(await LogIn(Anonymous, Email), 401, "LockedOut");
    }

    [Fact]
    public async Task Login_without_cookie_mode_is_refused()
    {
        await Register(Anonymous, Email);

        var r = await Anonymous.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });

        await AssertProblem(r, 400, "Log in with useCookies=true. Bearer tokens are turned off.");
    }

    [Fact]
    public async Task Session_cookie_login_is_allowed()
    {
        await Register(Anonymous, Email);

        var r = await Anonymous.PostAsJsonAsync("/api/auth/login?useSessionCookies=true", new { email = Email, password = Password });

        Assert.Equal(200, (int)r.StatusCode);
    }

    [Fact]
    public async Task A_short_password_is_rejected()
    {
        var errors = await Errors(await Register(Anonymous, Email, "elevenchars"));

        Assert.Equal("Passwords must be at least 12 characters.", (string?)errors["passwordTooShort"]![0]);
    }

    [Fact]
    public async Task A_long_password_needs_no_digits_or_symbols()
    {
        Assert.Equal(200, (int)(await Register(Anonymous, Email, "only lower case words")).StatusCode);
    }

    [Fact]
    public async Task Register_creates_a_tenant_named_after_the_email()
    {
        await Register(Anonymous, Email);
        // A refused registration leaves no tenant behind.
        await Register(Anonymous, Email);

        await using var db = Catalog();
        var tenant = await db.Tenants.SingleAsync(x => x.Id != PostgresFixture.TenantId);
        Assert.Equal(Email, tenant.Name);
        Assert.Equal(tenant.Id, (await db.Users.SingleAsync(x => x.Email == Email)).TenantId);
    }

    // Sessions from before tenants. Without the check, an ownership query would fail with a 500.
    [Theory]
    [InlineData(true, 200)]
    [InlineData(false, 401)]
    public async Task A_session_without_a_tenant_is_refused(bool withTenant, int status)
    {
        using var scope = Fx.Factory.Services.CreateScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(PostgresFixture.OwnerEmail))!;
        var principal = await scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<AppUser>>().CreateAsync(user);
        var identity = (ClaimsIdentity)principal.Identity!;
        if (!withTenant) identity.RemoveClaim(identity.FindFirst(AppClaims.Tenant));
        var options = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var ticket = new AuthenticationTicket(principal, new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow }, IdentityConstants.ApplicationScheme);
        var client = Fx.Factory.CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}");

        Assert.Equal(status, (int)(await client.GetAsync("/api/form-types")).StatusCode);
        Assert.Equal(status, (int)(await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task A_taken_email_is_rejected()
    {
        await Register(Anonymous, Email);

        var errors = await Errors(await Register(Anonymous, Email));

        Assert.Equal($"Username '{Email}' is already taken.", (string?)errors["duplicateUserName"]![0]);
    }

    [Fact]
    public async Task Registration_is_403_when_turned_off()
    {
        var client = Host(b => b.UseSetting(AuthSetup.AllowRegistration, "false")).CreateClient();

        await AssertProblem(await Register(client, Email), 403, "Registration is turned off.");
        await using var db = Catalog();
        Assert.False(await db.Users.AnyAsync(u => u.Id != PostgresFixture.OwnerId));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task Config_says_whether_registration_is_on(string setting, bool expected)
    {
        var client = Host(b => b.UseSetting(AuthSetup.AllowRegistration, setting)).CreateClient();

        var body = await Body(await client.GetAsync("/api/auth/config"));

        Assert.Equal(expected, (bool?)body["allowRegistration"]);
    }

    // The whole self-service path a new account takes, through the dev mailbox.
    [Fact]
    public async Task Confirm_then_reset_the_password_through_the_dev_mailbox()
    {
        await Register(Anonymous, Email);
        var confirm = await Body(await Anonymous.GetAsync($"/api/auth/dev/mailbox/{Email}"));
        Assert.Equal("Confirmation link", (string?)confirm["kind"]);
        var link = (string)confirm["secret"]!;
        Assert.DoesNotContain("&amp;", link);

        Assert.Equal(200, (int)(await Anonymous.GetAsync(new Uri(link).PathAndQuery)).StatusCode);
        Assert.Equal(200, (int)(await Anonymous.PostAsJsonAsync("/api/auth/forgotPassword", new { email = Email })).StatusCode);
        var reset = await Body(await Anonymous.GetAsync($"/api/auth/dev/mailbox/{Email}"));
        Assert.Equal("Password reset code", (string?)reset["kind"]);

        var newPassword = "a brand new passphrase";
        var r = await Anonymous.PostAsJsonAsync("/api/auth/resetPassword",
            new { email = Email, resetCode = (string)reset["secret"]!, newPassword });

        Assert.Equal(200, (int)r.StatusCode);
        await AssertProblem(await LogIn(Anonymous, Email), 401, "Failed");
        Assert.Equal(200, (int)(await LogIn(Anonymous, Email, newPassword)).StatusCode);
    }

    [Fact]
    public async Task Dev_mailbox_is_404_for_an_address_with_no_mail()
    {
        Assert.Equal(404, (int)(await Anonymous.GetAsync("/api/auth/dev/mailbox/nobody@example.com")).StatusCode);
    }

    [Theory]
    [InlineData("Development", "false")]
    [InlineData("Production", "true")]
    public async Task Dev_mailbox_exists_only_in_development_when_turned_on(string environment, string setting)
    {
        var client = Host(b => b.UseEnvironment(environment).UseSetting(DevMailbox.Setting, setting)).CreateClient();

        // Signed out, a URL with no endpoint is 401 (the fallback policy).
        Assert.Equal(401, (int)(await client.GetAsync("/api/auth/dev/mailbox/nobody@example.com")).StatusCode);
    }

    [Fact]
    public async Task Dev_mailbox_is_not_in_the_openapi_document()
    {
        var doc = await Body(await Client.GetAsync("/openapi/v1.json"));
        Assert.DoesNotContain(doc["paths"]!.AsObject(), p => p.Key.StartsWith("/api/dev"));
    }

    [Fact]
    public async Task Too_many_logins_from_one_address_are_429()
    {
        var client = Host(b => b.UseSetting(AuthSetup.RateLimitPerMinute, "2")).CreateClient();
        await LogIn(client, Email);
        await LogIn(client, Email);

        await AssertProblem(await LogIn(client, Email), 429, "Too many attempts. Try again in a minute.");
        Assert.Equal(401, (int)(await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Sign_in_keys_are_stored_in_the_database()
    {
        await SignedInClient(Email);

        await using var db = Catalog();
        Assert.NotEmpty(db.DataProtectionKeys);
    }

    [Fact]
    public async Task Create_user_command_makes_a_user_who_can_log_in()
    {
        var output = new StringWriter();

        var code = await UserCli.CreateUserAsync(Fx.Factory.Services, Email, null, new StringReader(Password + "\n"), output);

        Assert.Equal(0, code);
        Assert.Equal($"Created {Email}.", output.ToString().Trim());
        Assert.Equal(200, (int)(await LogIn(Anonymous, Email)).StatusCode);
        await using var db = Catalog();
        Assert.True((await db.Users.SingleAsync(u => u.Email == Email)).EmailConfirmed);
    }

    [Theory]
    [InlineData("not-an-email", Password, "'not-an-email' is not an email address.")]
    [InlineData(Email, "short", "Passwords must be at least 12 characters.")]
    [InlineData(Email, "", "Passwords must be at least 12 characters.")]
    public async Task Create_user_command_reports_bad_input(string email, string password, string message)
    {
        var output = new StringWriter();

        var code = await UserCli.CreateUserAsync(Fx.Factory.Services, email, null, new StringReader(password), output);

        Assert.Equal(1, code);
        Assert.Equal(message, output.ToString().Split(Environment.NewLine)[0]);
        await using var db = Catalog();
        Assert.False(await db.Users.AnyAsync(u => u.Id != PostgresFixture.OwnerId));
    }

    [Fact]
    public async Task Forgot_password_sends_nothing_for_an_unconfirmed_email()
    {
        var log = new ListLogger();
        var client = Host(b => b.ConfigureServices(s => s.AddSingleton<ILogger<LoggingEmailSender>>(log))).CreateClient();
        await Register(client, Email);
        log.Lines.Clear();

        Assert.Equal(200, (int)(await client.PostAsJsonAsync("/api/auth/forgotPassword", new { email = Email })).StatusCode);

        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task Forgot_password_logs_the_reset_code_in_development()
    {
        var log = new ListLogger();
        var client = Host(b => b.ConfigureServices(s => s.AddSingleton<ILogger<LoggingEmailSender>>(log))).CreateClient();
        await Register(client, Email);
        // Identity sends a reset code only to a confirmed address.
        await using (var db = Catalog()) await db.Users.Where(u => u.Email == Email).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, true));
        log.Lines.Clear();

        var r = await client.PostAsJsonAsync("/api/auth/forgotPassword", new { email = Email });

        Assert.Equal(200, (int)r.StatusCode);
        var line = Assert.Single(log.Lines);
        Assert.StartsWith($"Information Password reset code for {Email}: ", line);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Email_sender_never_logs_the_secret_outside_development(string environment)
    {
        var log = new ListLogger();
        var user = new AppUser { Id = Guid.NewGuid(), Email = Email };
        var sender = new LoggingEmailSender(log, new Env(environment));

        await sender.SendPasswordResetCodeAsync(user, Email, "secret-code");
        await sender.SendPasswordResetLinkAsync(user, Email, "https://x/secret-link");
        await sender.SendConfirmationLinkAsync(user, Email, "https://x/secret-confirm");

        Assert.Equal(3, log.Lines.Count);
        Assert.All(log.Lines, l => Assert.DoesNotContain("secret", l));
        Assert.All(log.Lines, l => Assert.StartsWith("Warning", l));
        Assert.Contains($"Warning Password reset link for user {user.Id} not sent: no mail provider is configured.", log.Lines);
    }

    [Fact]
    public async Task Email_sender_logs_links_in_development()
    {
        var log = new ListLogger();
        var sender = new LoggingEmailSender(log, new Env(Environments.Development));

        await sender.SendPasswordResetLinkAsync(new AppUser { Email = Email }, Email, "https://x/reset");
        await sender.SendConfirmationLinkAsync(new AppUser { Email = Email }, Email, "https://x/confirm");

        Assert.Equal(
            [$"Information Password reset link for {Email}: https://x/reset", $"Information Confirmation link for {Email}: https://x/confirm"],
            log.Lines);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Host(Action<IWebHostBuilder> configure) =>
        Fx.Factory.WithWebHostBuilder(configure);

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "FormBuilder.Api";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class ListLogger : ILogger<LoggingEmailSender>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{logLevel} {formatter(state, exception)}");
    }
}
