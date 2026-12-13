using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// Puts the tenant in the session cookie, so an ownership check needs no query.
public sealed class TenantClaims(UserManager<AppUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser>(users, options)
{
    public const string TenantId = "tenant_id";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(TenantId, user.TenantId.ToString()));
        return identity;
    }
}
