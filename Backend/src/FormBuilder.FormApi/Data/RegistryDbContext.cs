using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Data;

// Which tenants have a database. Never join it with TenantDbContext: each tenant has its own
// database, and PostgreSQL cannot join two.
// CatalogDbContext holds the migrations of its tables. A tenant gets a row from the first request of
// one of its users (TenantProvisioner.RegisterAsync).
public class RegistryDbContext(DbContextOptions<RegistryDbContext> options) : DbContext(options)
{
    public DbSet<RegisteredTenant> Tenants => Set<RegisteredTenant>();

    // Links from before issue #22, which do not name their tenant. Nothing adds rows.
    public DbSet<OldShareLink> OldShareLinks => Set<OldShareLink>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b) => b.Entity<OldShareLink>().HasKey(x => x.Token);
}
