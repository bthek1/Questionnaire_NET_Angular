using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// Which tenants have a database. Never join it with TenantDbContext: each tenant has its own
// database, and PostgreSQL cannot join two.
// Until the users get their own database (issue #23), its tables are in the same one as theirs,
// and CatalogDbContext holds the migrations.
public class RegistryDbContext(DbContextOptions<RegistryDbContext> options) : DbContext(options)
{
    public DbSet<RegisteredTenant> Tenants => Set<RegisteredTenant>();

    // Links from before issue #22, which do not name their tenant. Nothing adds rows.
    public DbSet<OldShareLink> OldShareLinks => Set<OldShareLink>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b) => b.Entity<OldShareLink>().HasKey(x => x.Token);
}
