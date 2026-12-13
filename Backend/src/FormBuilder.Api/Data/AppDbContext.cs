using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// TimeProvider and VisitorIdentity come from DI in the app; tests that build the context directly
// get the system clock and write events without a visitor.
// IdentityUserContext, not IdentityDbContext: users without role tables, because nothing uses roles yet.
public class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider? time = null, VisitorIdentity? visitor = null)
    : IdentityUserContext<AppUser, Guid>(options), IDataProtectionKeyContext
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<FormType> FormTypes => Set<FormType>();
    public DbSet<Form> Forms => Set<Form>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();
    public DbSet<FormEvent> FormEvents => Set<FormEvent>();
    public IQueryable<FormEvent> RespondentEvents => FormEvents.Where(x => x.Seq != null);

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    // Cookie and reset-code keys. Kept in the database so a restart or a new
    // container does not sign everyone out.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    // Snake case names from the DbSet and property names: form_types,
    // pk_form_types, ix_forms_form_type_id, ... Set here, not by each caller,
    // so the app, the tests and the EF tools always agree.
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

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

        b.Entity<FormType>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.FormJson).HasColumnType("jsonb");
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<BatteryType>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(255);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Battery>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(255);
            e.HasAlternateKey(x => x.ShareToken);
            e.HasOne(x => x.BatteryType).WithMany()
                .HasForeignKey(x => x.BatteryTypeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Form>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_forms_battery_order", "battery_order >= 0"));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(255);
            e.Property(x => x.AnswersJson).HasColumnType("jsonb");
            e.Property(x => x.FormJsonSnapshot).HasColumnType("jsonb");
            e.Property(x => x.MetricsJson).HasColumnType("jsonb");
            e.HasAlternateKey(x => x.ShareToken);
            e.HasOne(x => x.FormType).WithMany()
                .HasForeignKey(x => x.FormTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Battery).WithMany(x => x.Forms)
                .HasForeignKey(x => x.BatteryId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<FormEvent>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_form_events_seq", "seq >= 0");
                t.HasCheckConstraint("ck_form_events_server_type", "(seq IS NULL) = (type IN ('created', 'submitted'))");
            });
            e.Property(x => x.Type).HasMaxLength(32);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => new { x.FormId, x.Seq }).IsUnique();
            e.HasIndex(x => new { x.FormId, x.Type }).IsUnique().HasFilter("seq IS NULL");
            e.HasOne<Form>().WithMany()
                .HasForeignKey(x => x.FormId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Type).HasMaxLength(64);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            // The dispatcher polls for these. The index stays small: published rows leave it.
            e.HasIndex(x => x.CreatedAt).HasFilter("published_at IS NULL");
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
        var now = _time.GetUtcNowMicros();
        // Here for the same reason as the form event below: Identity's register endpoint
        // creates the user itself, and no user may exist without a tenant.
        foreach (var entry in ChangeTracker.Entries<AppUser>().ToList())
        {
            if (entry.State != EntityState.Added || entry.Entity.TenantId != Guid.Empty) continue;
            var tenant = new Tenant { Name = entry.Entity.Email ?? "" };
            Tenants.Add(tenant);
            entry.Entity.TenantId = tenant.Id;
        }
        // ToList: adding the events below changes the tracker.
        foreach (var entry in ChangeTracker.Entries<ITimestamped>().ToList())
        {
            // Here, not in each endpoint, so no way to create a form can miss its event.
            if (entry is { State: EntityState.Added, Entity: Form form })
                FormEvents.Add(new FormEvent
                {
                    FormId = form.Id, Type = FormEvent.Created, ClientAt = now, ServerAt = now,
                    VisitorId = visitor?.GetOrCreate(),
                });

            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
