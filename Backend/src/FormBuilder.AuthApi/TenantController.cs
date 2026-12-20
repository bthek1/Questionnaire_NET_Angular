using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.AuthApi;

public record RenameTenantRequest([Required, MaxLength(256)] string? Name);

// Id: the `sub` of the user's access tokens, which the change history of FormApi records (issue #26).
public record TenantUserDto(Guid Id, string Email);

public record TenantDto(string Name, List<TenantUserDto> Users);

// The tenant of the session. No action here takes a tenant id, so nobody can ask for another one.
[ApiController]
[Route("api/auth/tenant")]
[Tags("Tenant")]
[Consumes("application/json")]
public sealed class TenantController : ControllerBase
{
    [HttpGet]
    [EndpointName("GetTenant")]
    public async Task<Ok<TenantDto>> Get(AuthDbContext db) =>
        TypedResults.Ok(await Load(db, User.TenantId()));

    [HttpPatch]
    [EndpointName("RenameTenant")]
    public async Task<Results<Ok<TenantDto>, ValidationProblem>> Rename(RenameTenantRequest req, AuthDbContext db)
    {
        var id = User.TenantId();
        var tenant = await db.Tenants.SingleAsync(x => x.Id == id);
        tenant.Name = req.Name!.Trim();
        await db.SaveChangesAsync();
        return TypedResults.Ok(await Load(db, id));
    }

    private static Task<TenantDto> Load(AuthDbContext db, Guid id) =>
        db.Tenants.Where(x => x.Id == id)
            .Select(x => new TenantDto(x.Name, db.Users.Where(u => u.TenantId == x.Id).OrderBy(u => u.Email).Select(u => new TenantUserDto(u.Id, u.Email!)).ToList()))
            .SingleAsync();
}
