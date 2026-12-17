using Microsoft.EntityFrameworkCore;

namespace FormBuilder.FormApi.Data;

// Only for the migrations of the catalog database. The app reads and writes it through
// RegistryDbContext. The users, tenant names and keys here are from before the auth database
// (issue #23, phase 2): `split-auth` in AuthApi copies them, nothing else uses them, and phase 5
// removes them. They are plain classes with the columns of the Identity tables, so FormApi needs no
// Identity package and the model still matches the migrations.
public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<CatalogTenant> Tenants => Set<CatalogTenant>();

    public DbSet<OldShareLink> OldShareLinks => Set<OldShareLink>();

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

        b.Entity<CatalogUser>(e =>
        {
            e.ToTable("asp_net_users");
            e.HasIndex(x => x.NormalizedEmail).HasDatabaseName("ix_asp_net_users_normalized_email");
            e.HasIndex(x => x.NormalizedUserName).IsUnique().HasDatabaseName("ix_asp_net_users_normalized_user_name");
            e.HasOne<CatalogTenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            foreach (var name in new[] { "Email", "NormalizedEmail", "NormalizedUserName", "UserName" })
                e.Property(name).HasMaxLength(256);
        });
        b.Entity<CatalogUserClaim>(e =>
        {
            e.ToTable("asp_net_user_claims");
            e.HasOne<CatalogUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CatalogUserLogin>(e =>
        {
            e.ToTable("asp_net_user_logins");
            e.HasKey(x => new { x.LoginProvider, x.ProviderKey });
            e.HasOne<CatalogUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CatalogUserToken>(e =>
        {
            e.ToTable("asp_net_user_tokens");
            e.HasKey(x => new { x.UserId, x.LoginProvider, x.Name });
            e.HasOne<CatalogUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CatalogDataProtectionKey>().ToTable("data_protection_keys");

        b.Entity<CatalogTenant>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            // As long as an email, which is the first name of a tenant.
            e.Property(x => x.Name).HasMaxLength(256);
        });

        b.Entity<CatalogProcessedMessage>(e =>
        {
            e.HasKey(x => x.MessageId);
            e.ToTable("processed_messages");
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

public class CatalogUser
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string? UserName { get; set; }
    public string? NormalizedUserName { get; set; }
    public string? Email { get; set; }
    public string? NormalizedEmail { get; set; }
    public bool EmailConfirmed { get; set; }
    public string? PasswordHash { get; set; }
    public string? SecurityStamp { get; set; }
    public string? ConcurrencyStamp { get; set; }
    public string? PhoneNumber { get; set; }
    public bool PhoneNumberConfirmed { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public bool LockoutEnabled { get; set; }
    public int AccessFailedCount { get; set; }
}

public class CatalogUserClaim
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public string? ClaimType { get; set; }
    public string? ClaimValue { get; set; }
}

public class CatalogUserLogin
{
    public string LoginProvider { get; set; } = "";
    public string ProviderKey { get; set; } = "";
    public string? ProviderDisplayName { get; set; }
    public Guid UserId { get; set; }
}

public class CatalogUserToken
{
    public Guid UserId { get; set; }
    public string LoginProvider { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Value { get; set; }
}

public class CatalogDataProtectionKey
{
    public int Id { get; set; }
    public string? FriendlyName { get; set; }
    public string? Xml { get; set; }
}

public class CatalogProcessedMessage
{
    public Guid MessageId { get; set; }
    public DateTime ProcessedAt { get; set; }
}
