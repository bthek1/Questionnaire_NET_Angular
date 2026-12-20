using System.Security.Claims;

namespace FormBuilder.FormApi.Commands;

/// <summary>
/// Who creates a form or battery. The owner creates from their own types (`POST /api/forms`).
/// Anyone on the public page of a tenant creates from its public types, and the row is
/// `created_by_visitor`, also when a user of the tenant made it there.
/// </summary>
public abstract record Creator
{
    private Creator() { }

    public sealed record Owner(ClaimsPrincipal User) : Creator;

    public sealed record Visitor(Guid TenantId) : Creator;
}
