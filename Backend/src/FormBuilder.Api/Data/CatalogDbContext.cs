using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// What the app needs before it knows the tenant: users, tenants and keys. Never join it with
// TenantDbContext: each tenant gets its own database (issue #22), and PostgreSQL cannot join two.
// IdentityUserContext, not IdentityDbContext: users without role tables, because nothing uses roles yet.
public class CatalogDbContext(DbContextOptions<CatalogDbContext> options, TimeProvider? time = null)
    : IdentityUserContext<AppUser, Guid>(options), IDataProtectionKeyContext
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DbSet<Tenant> Tenants => Set<Tenant>();

    // Only in the catalog's own database, so do not query it while Tenancy:SplitDatabases is off.
    public DbSet<OldShareLink> OldShareLinks => Set<OldShareLink>();

    // Here and not beside the outbox, because OwnerEmailWorker reads the users in the same transaction.
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    // Cookie and reset-code keys. Kept in the database so a restart or a new
    // container does not sign everyone out.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        Configure(b);
        b.Entity<OldShareLink>(e =>
        {
            e.HasKey(x => x.Token);
            e.Property(x => x.Token).ValueGeneratedNever();
            e.Property(x => x.Kind).HasMaxLength(16);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    internal static void Configure(ModelBuilder b)
    {
        // Identity sets its table and index names explicitly (AspNetUsers, EmailIndex),
        // so the snake case convention does not reach them.
        b.Entity<AppUser>(e =>
        {
            e.ToTable("asp_net_users");
            e.HasIndex(x => x.NormalizedEmail).HasDatabaseName("ix_asp_net_users_normalized_email");
            e.HasIndex(x => x.NormalizedUserName).HasDatabaseName("ix_asp_net_users_normalized_user_name");
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<IdentityUserClaim<Guid>>().ToTable("asp_net_user_claims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("asp_net_user_logins");
        b.Entity<IdentityUserToken<Guid>>().ToTable("asp_net_user_tokens");

        b.Entity<Tenant>(e =>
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

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimes();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        StampTimes();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void StampTimes()
    {
        // Here, because Identity's register endpoint creates the user itself, and no user may
        // exist without a tenant.
        foreach (var entry in ChangeTracker.Entries<AppUser>().ToList())
        {
            if (entry.State != EntityState.Added || entry.Entity.TenantId != Guid.Empty) continue;
            var tenant = new Tenant { Name = entry.Entity.Email ?? "" };
            Tenants.Add(tenant);
            entry.Entity.TenantId = tenant.Id;
        }
        ChangeTracker.StampTimes(_time.GetUtcNowMicros());
    }
}
