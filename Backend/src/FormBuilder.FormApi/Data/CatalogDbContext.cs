using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using FormBuilder.FormApi.Auth;

namespace FormBuilder.FormApi.Data;

// Only for the migrations of the catalog database. The app reads and writes it through
// RegistryDbContext. The users, tenant names and keys here are from before the auth database
// (issue #23, phase 2): `split-auth` copies them, nothing else uses them, and phase 5 removes them.
public class CatalogDbContext(DbContextOptions<CatalogDbContext> options)
    : IdentityUserContext<AppUser, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<CatalogTenant> Tenants => Set<CatalogTenant>();

    public DbSet<OldShareLink> OldShareLinks => Set<OldShareLink>();

    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<OldShareLink>(e =>
        {
            e.HasKey(x => x.Token);
            e.Property(x => x.Token).ValueGeneratedNever();
            e.Property(x => x.Kind).HasMaxLength(16);
            e.HasOne<CatalogTenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        // Identity sets its table and index names explicitly (AspNetUsers, EmailIndex),
        // so the snake case convention does not reach them.
        b.Entity<AppUser>(e =>
        {
            e.ToTable("asp_net_users");
            e.HasIndex(x => x.NormalizedEmail).HasDatabaseName("ix_asp_net_users_normalized_email");
            e.HasIndex(x => x.NormalizedUserName).HasDatabaseName("ix_asp_net_users_normalized_user_name");
            e.HasOne<CatalogTenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<IdentityUserClaim<Guid>>().ToTable("asp_net_user_claims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("asp_net_user_logins");
        b.Entity<IdentityUserToken<Guid>>().ToTable("asp_net_user_tokens");

        b.Entity<CatalogTenant>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            // As long as an email, which is the first name of a tenant.
            e.Property(x => x.Name).HasMaxLength(256);
        });

        b.Entity<ProcessedMessage>(e =>
        {
            e.HasKey(x => x.MessageId);
            e.Property(x => x.MessageId).ValueGeneratedNever();
        });
    }
}

// The columns of Tenant and of RegisteredTenant.
public class CatalogTenant : ITimestamped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public DateTime? ProvisionedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
