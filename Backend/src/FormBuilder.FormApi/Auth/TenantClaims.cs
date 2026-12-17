using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FormBuilder.FormApi.Auth;

// Puts the tenant and the permissions in the session cookie, so an access check needs no query.
// They are refreshed with the check of the security stamp (AuthSetup).
// Settings (configuration keys):
//   Broker:Admins   emails, separated by commas, that may see the RabbitMQ page. "*" means every
//                   signed-in user. Unset: nobody.
public sealed class TenantClaims(UserManager<AppUser> users, IOptions<IdentityOptions> options, IConfiguration config)
    : UserClaimsPrincipalFactory<AppUser>(users, options)
{
    public const string BrokerAdmins = "Broker:Admins";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AppClaims.Tenant, user.TenantId.ToString()));
        if (MayReadBroker(user)) identity.AddClaim(new Claim(AppClaims.Permission, AppClaims.ReadBroker));
        return identity;
    }

    // Anyone can register an address that is not theirs, so a listed email counts only once confirmed.
    private bool MayReadBroker(AppUser user)
    {
        var admins = (config[BrokerAdmins] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return admins.Contains("*") || (user.EmailConfirmed && admins.Contains(user.Email, StringComparer.OrdinalIgnoreCase));
    }
}
