using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FormBuilder.FormApi.Data;

// The forms of a tenant and everything that belongs to them. See RegistryDbContext for the list of tenants.
// TimeProvider comes from DI in the app; tests that build the context directly get the system clock.
public class TenantDbContext(DbContextOptions<TenantDbContext> options, TimeProvider? time = null)
    : DbContext(options)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DbSet<FormType> FormTypes => Set<FormType>();
    public DbSet<Form> Forms => Set<Form>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();

    // Here and not in the catalog, because the submit writes it in the same SQL statement as the form.
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<CommandLogEntry> CommandLog => Set<CommandLogEntry>();

    // The respondent's interactions, numbered by the browser: what fold, replay, resume and the
    // activity page read (issue #31).
    public IQueryable<CommandLogEntry> RespondentLog => CommandLog.Where(x => x.Seq != null);

    // Snake case names from the DbSet and property names: form_types,
    // pk_form_types, ix_forms_form_type_id, ... Set here, not by each caller,
    // so the app, the tests and the EF tools always agree.
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // tenant_id has no foreign key and no index: the tenants are in the catalog, and all rows here have the same one.
        b.Entity<FormType>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(255);
            e.Property(x => x.FormJson).HasColumnType("jsonb");
        });

        b.Entity<BatteryType>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(255);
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

        b.Entity<OutboxMessage>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Type).HasMaxLength(64);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            // The dispatcher polls for these. The index stays small: published rows leave it.
            e.HasIndex(x => x.CreatedAt).HasFilter("published_at IS NULL");
        });

        b.Entity<CommandLogEntry>(e =>
        {
            e.ToTable("command_log", t =>
            {
                t.HasCheckConstraint("ck_command_log_seq", "seq >= 0");
                // A respondent row has all three, every other row none.
                t.HasCheckConstraint("ck_command_log_respondent",
                    "(seq IS NULL) = (payload_json IS NULL) AND (seq IS NULL) = (client_at IS NULL)");
            });
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Command).HasMaxLength(64);
            e.Property(x => x.Entity).HasMaxLength(32);
            e.Property(x => x.Action).HasMaxLength(16);
            e.Property(x => x.Label).HasMaxLength(255);
            e.Property(x => x.ChangesJson).HasColumnType("jsonb");
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => x.At).IsDescending();
            e.HasIndex(x => new { x.Entity, x.EntityId });
            // The respondent log of a form, and the idempotency of a resent batch.
            e.HasIndex(x => new { x.EntityId, x.Seq }).IsUnique().HasFilter("seq IS NOT NULL");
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
        ChangeTracker.StampTimes(now);
    }
}

// For `dotnet ef`, which has no request to take the tenant from. It reads only the model.
public class TenantDbContextDesignFactory : IDesignTimeDbContextFactory<TenantDbContext>
{
    public TenantDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql().Options);
}
