using System.Net;
using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// Used instead of LoggingEmailSender when SMTP_URL is set.
// Settings (configuration keys):
//   SMTP_URL     for example smtp://localhost:1025. Plain SMTP without a login or TLS, as Mailpit
//                or a relay on the same network offers.
//   EMAIL_FROM   the sender. Default form-builder@localhost.
public sealed class SmtpEmailSender(IConfiguration config, IHostEnvironment env, DevMailbox mailbox, ILogger<SmtpEmailSender> log)
    : IEmailSender<AppUser>, IOwnerMailer
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink) =>
        TrySendAsync(user, email, "Confirmation link", "Confirm your email address", "Open this link to confirm your email address:", confirmationLink);

    public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) =>
        TrySendAsync(user, email, "Password reset link", "Reset your password", "Open this link to choose a new password:", resetLink);

    public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) =>
        TrySendAsync(user, email, "Password reset code", "Your password reset code", "Enter this code on the reset page to choose a new password:", resetCode);

    // Throws when it fails: the worker then tries again.
    public async Task SendFormSubmittedAsync(IReadOnlyCollection<AppUser> users, string resultsLink, CancellationToken ct)
    {
        var to = users.Select(x => x.Email!).ToList();
        try
        {
            await SendAsync(string.Join(", ", users.Select(x => x.Id)), to, "Form submitted", "A form was submitted",
                "Someone submitted one of your forms. Open the results:", resultsLink, ct);
        }
        // The server refused some addresses, and the others have the email. A retry would send
        // it to those again.
        catch (SmtpFailedRecipientException e) when (Refused(e) < to.Count)
        {
            log.LogError("Form submitted: the mail server refused {Refused} of {Total} addresses.", Refused(e), to.Count);
        }
    }

    private static int Refused(SmtpFailedRecipientException e) =>
        e is SmtpFailedRecipientsException many ? many.InnerExceptions.Length : 1;

    // Logged, not thrown: the account already exists, and an error from forgotPassword would
    // tell a stranger that an address has an account. The user can ask for the email again.
    private async Task TrySendAsync(AppUser user, string to, string kind, string subject, string intro, string secret)
    {
        try
        {
            await SendAsync(user.Id.ToString(), [to], kind, subject, intro, secret, CancellationToken.None);
        }
        catch (Exception e) when (e is SmtpException or OperationCanceledException)
        {
            log.LogError(e, "{Kind} for user {UserId} not sent.", kind, user.Id);
        }
    }

    private async Task SendAsync(string userIds, IReadOnlyCollection<string> to, string kind, string subject, string intro, string secret, CancellationToken ct)
    {
        if (env.IsDevelopment())
            foreach (var address in to) mailbox.Put(address, kind, secret);

        var server = new Uri(config["SMTP_URL"]!);
        using var client = new SmtpClient(server.Host, server.IsDefaultPort ? 25 : server.Port);
        // Identity HTML-encodes links, and this body is plain text.
        using var message = new MailMessage(config["EMAIL_FROM"] ?? "form-builder@localhost", string.Join(",", to), subject, $"{intro}\n\n{WebUtility.HtmlDecode(secret)}\n");
        // SmtpClient.Timeout does not apply to the async call.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        await client.SendMailAsync(message, timeout.Token);
        log.LogInformation("{Kind} for user {UserId} sent.", kind, userIds);
    }
}
