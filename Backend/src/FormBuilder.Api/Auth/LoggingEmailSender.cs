using Microsoft.AspNetCore.Identity;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// There is no mail provider yet. Development logs the link or code so a developer
// can finish the flow. Other environments log only that a mail was not sent,
// because a reset code in a production log would let anyone with log access take
// over the account.
public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> log, IHostEnvironment env, DevMailbox? mailbox = null) : IEmailSender<AppUser>
{
    public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink) =>
        Send(user, "Confirmation link", confirmationLink);

    public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) =>
        Send(user, "Password reset link", resetLink);

    public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) =>
        Send(user, "Password reset code", resetCode);

    private Task Send(AppUser user, string kind, string secret)
    {
        if (env.IsDevelopment())
        {
            log.LogInformation("{Kind} for {Email}: {Secret}", kind, user.Email, secret);
            mailbox?.Put(user.Email!, kind, secret);
        }
        else
            log.LogWarning("{Kind} for user {UserId} not sent: no mail provider is configured.", kind, user.Id);
        return Task.CompletedTask;
    }
}
