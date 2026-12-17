using Microsoft.AspNetCore.Identity;

namespace FormBuilder.FormApi.Auth;

// Guid keys like every other table. The email is also the user name.
public class AppUser : IdentityUser<Guid>
{
    // AuthDbContext creates a tenant for a new user that has none.
    public Guid TenantId { get; set; }
}
