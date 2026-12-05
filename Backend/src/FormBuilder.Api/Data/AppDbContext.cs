using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// TimeProvider comes from DI in the app; tests that build the context directly get the system clock.
public class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider? time = null) : DbContext(options)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DbSet<FormType> FormTypes => Set<FormType>();
    public DbSet<Form> Forms => Set<Form>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();

    // Snake case names from the DbSet and property names: form_types,
    // pk_form_types, ix_forms_form_type_id, ... Set here, not by each caller,
    // so the app, the tests and the EF tools always agree.
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b)
    {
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
            e.Property(x => x.FormTypeIds).HasColumnType("jsonb");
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
        foreach (var entry in ChangeTracker.Entries<ITimestamped>())
        {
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
