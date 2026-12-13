using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// The whole schema in one database, as it is while Tenancy:SplitDatabases is off (issue #22). For
// its migrations, and for rows without a tenant, which the model of TenantDbContext does not allow.
public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityUserContext<AppUser, Guid>(options)
{
    // The DbSet names are the table names.
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<FormType> FormTypes => Set<FormType>();
    public DbSet<Form> Forms => Set<Form>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();
    public DbSet<FormEvent> FormEvents => Set<FormEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        CatalogDbContext.Configure(b);
        TenantDbContext.Configure(b);
        // Not in TenantDbContext: the tenants are in the other context.
        b.Entity<FormType>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<BatteryType>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
