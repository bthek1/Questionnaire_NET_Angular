using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Data;

// The tenant whose data a request works on: from the URL on a public endpoint, from the
// session on an owner endpoint. It says where to look and grants no access (Ownership).
// Set once, so nothing can switch a request to another tenant halfway.
public sealed class CurrentTenant
{
    private Guid? _id;

    public Guid Id => _id ?? throw new InvalidOperationException("This request has no tenant.");

    public void Set(Guid id)
    {
        if (_id is not null) throw new InvalidOperationException("The tenant of this request is already set.");
        _id = id;
    }
}

public static class TenantScopes
{
    // For work on a tenant outside its own requests. TenantDbContext needs the tenant when it is made.
    public static AsyncServiceScope CreateTenantScope(this IServiceScopeFactory scopes, Guid tenant)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentTenant>().Set(tenant);
        return scope;
    }

    // The database of the scope's tenant, for the dispatcher and the workers. See Database.BackgroundConnectionString.
    public static TenantDbContext GetBackgroundDb(this AsyncServiceScope scope)
    {
        var db = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
        db.Database.SetConnectionString(Database.BackgroundConnectionString(db.Database.GetConnectionString()!));
        return db;
    }
}
