using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Api.Data;

// Initial created the Django schema names, so the same migrations run on a fresh
// database and on one Django created (see DjangoAdoption). RenameQuestionnaireToForm
// then moved every name to the forms_* scheme below.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<FormType> FormTypes => Set<FormType>();
    public DbSet<Form> Forms => Set<Form>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<FormType>(e =>
        {
            e.ToTable("forms_formtype");
            e.HasKey(x => x.Id).HasName("forms_formtype_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.Title).HasColumnName("title").HasMaxLength(255);
            e.Property(x => x.FormJson).HasColumnName("form_json").HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        b.Entity<BatteryType>(e =>
        {
            e.ToTable("forms_batterytype");
            e.HasKey(x => x.Id).HasName("forms_batterytype_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.Title).HasColumnName("title").HasMaxLength(255);
            e.Property(x => x.Description).HasColumnName("description");
            e.Property(x => x.FormTypeIds).HasColumnName("form_type_ids").HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        b.Entity<Battery>(e =>
        {
            e.ToTable("forms_battery");
            e.HasKey(x => x.Id).HasName("forms_battery_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.BatteryTypeId).HasColumnName("battery_type_id");
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(255);
            e.Property(x => x.ShareToken).HasColumnName("share_token");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasAlternateKey(x => x.ShareToken).HasName("forms_battery_share_token_key");
            e.HasIndex(x => x.BatteryTypeId).HasDatabaseName("forms_battery_battery_type_id");
            e.HasOne(x => x.BatteryType).WithMany()
                .HasForeignKey(x => x.BatteryTypeId)
                .HasConstraintName("forms_battery_battery_type_id_fk")
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Form>(e =>
        {
            e.ToTable("forms_form", t =>
                t.HasCheckConstraint("forms_form_battery_order_check", "battery_order >= 0"));
            e.HasKey(x => x.Id).HasName("forms_form_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.FormTypeId).HasColumnName("form_type_id");
            e.Property(x => x.BatteryId).HasColumnName("battery_id");
            e.Property(x => x.BatteryOrder).HasColumnName("battery_order");
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(255);
            e.Property(x => x.ShareToken).HasColumnName("share_token");
            e.Property(x => x.AnswersJson).HasColumnName("answers_json").HasColumnType("jsonb");
            e.Property(x => x.FormJsonSnapshot).HasColumnName("form_json_snapshot").HasColumnType("jsonb");
            e.Property(x => x.MetricsJson).HasColumnName("metrics_json").HasColumnType("jsonb");
            e.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasAlternateKey(x => x.ShareToken).HasName("forms_form_share_token_key");
            e.HasIndex(x => x.FormTypeId).HasDatabaseName("forms_form_form_type_id");
            e.HasIndex(x => x.BatteryId).HasDatabaseName("forms_form_battery_id");
            e.HasOne(x => x.FormType).WithMany()
                .HasForeignKey(x => x.FormTypeId)
                .HasConstraintName("forms_form_form_type_id_fk")
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Battery).WithMany(x => x.Forms)
                .HasForeignKey(x => x.BatteryId)
                .HasConstraintName("forms_form_battery_id_fk")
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

    // Django auto_now_add / auto_now.
    private void StampTimes()
    {
        var now = Clock.UtcNow();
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
