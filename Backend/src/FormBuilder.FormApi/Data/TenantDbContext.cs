using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FormBuilder.FormApi.Data;

// The forms of a tenant and everything that belongs to them. See RegistryDbContext for the list of tenants.
// TimeProvider and VisitorIdentity come from DI in the app; tests that build the context directly
// get the system clock and write events without a visitor.
public class TenantDbContext(DbContextOptions<TenantDbContext> options, TimeProvider? time = null, VisitorIdentity? visitor = null)
    : DbContext(options)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DbSet<FormType> FormTypes => Set<FormType>();
    public DbSet<Form> Forms => Set<Form>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();
    public DbSet<FormEvent> FormEvents => Set<FormEvent>();
    public IQueryable<FormEvent> RespondentEvents => FormEvents.Where(x => x.Seq != null);

    // Here and not in the catalog, because the submit writes it in the same SQL statement as the form.
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<CommandLogEntry> CommandLog => Set<CommandLogEntry>();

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

        b.Entity<CommandLogEntry>(e =>
        {
            e.ToTable("command_log");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Command).HasMaxLength(64);
            e.Property(x => x.Entity).HasMaxLength(32);
            e.Property(x => x.Action).HasMaxLength(16);
            e.Property(x => x.Label).HasMaxLength(255);
            e.Property(x => x.ChangesJson).HasColumnType("jsonb");
            e.HasIndex(x => x.At).IsDescending();
            e.HasIndex(x => new { x.Entity, x.EntityId });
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
        // Here, not in each endpoint, so no way to create a form can miss its event.
        // ToList: adding the events changes the tracker.
        foreach (var entry in ChangeTracker.Entries<Form>().Where(x => x.State == EntityState.Added).ToList())
            FormEvents.Add(new FormEvent
            {
                FormId = entry.Entity.Id, Type = FormEvent.Created, ClientAt = now, ServerAt = now,
                VisitorId = visitor?.GetOrCreate(),
            });
        ChangeTracker.StampTimes(now);
    }
}

// For `dotnet ef`, which has no request to take the tenant from. It reads only the model.
public class TenantDbContextDesignFactory : IDesignTimeDbContextFactory<TenantDbContext>
{
    public TenantDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql().Options);
}
