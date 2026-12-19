using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Data;

// Which tenants have a database. Never join it with TenantDbContext: each tenant has its own
// database, and PostgreSQL cannot join two.
// It also holds the migrations of the catalog (Data/CatalogMigrations). A tenant gets a row from the
// first request of one of its users (TenantProvisioner.RegisterAsync).
public class RegistryDbContext(DbContextOptions<RegistryDbContext> options) : DbContext(options)
{
    public DbSet<RegisteredTenant> Tenants => Set<RegisteredTenant>();

    // Links from before issue #22, which do not name their tenant. Nothing adds rows.
    public DbSet<OldShareLink> OldShareLinks => Set<OldShareLink>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<RegisteredTenant>().Property(x => x.Id).ValueGeneratedNever();
        b.Entity<OldShareLink>(e =>
        {
            e.HasKey(x => x.Token);
            e.Property(x => x.Token).ValueGeneratedNever();
            e.Property(x => x.Kind).HasMaxLength(16);
            e.HasOne<RegisteredTenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
