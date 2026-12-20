using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.AuthApi;

public record RenameTenantRequest([Required, MaxLength(256)] string? Name);

// Id: the `sub` of the user's access tokens, which the change history of FormApi records (issue #26).
public record TenantUserDto(Guid Id, string Email);

public record TenantDto(string Name, List<TenantUserDto> Users);

// The tenant of the session. No endpoint here takes a tenant id, so nobody can ask for another one.
public static class TenantEndpoints
{
    public static void MapTenantEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth/tenant").WithTags("Tenant");

        g.MapGet("", async Task<Ok<TenantDto>> (ClaimsPrincipal user, AuthDbContext db) =>
            TypedResults.Ok(await Load(db, user.TenantId())))
            .WithName("GetTenant");

        g.MapPatch("", async Task<Results<Ok<TenantDto>, ValidationProblem>> (RenameTenantRequest req, ClaimsPrincipal user, AuthDbContext db) =>
        {
            var id = user.TenantId();
            var tenant = await db.Tenants.SingleAsync(x => x.Id == id);
            tenant.Name = req.Name!.Trim();
            await db.SaveChangesAsync();
            return TypedResults.Ok(await Load(db, id));
        })
            .WithName("RenameTenant");
    }

    private static Task<TenantDto> Load(AuthDbContext db, Guid id) =>
        db.Tenants.Where(x => x.Id == id)
            .Select(x => new TenantDto(x.Name, db.Users.Where(u => u.TenantId == x.Id).OrderBy(u => u.Email).Select(u => new TenantUserDto(u.Id, u.Email!)).ToList()))
            .SingleAsync();
}
