using Microsoft.EntityFrameworkCore;

namespace QuestionnaireBuilder.Api.Data;

// Table, column, constraint and index names copy the Django schema exactly, so the
// same migrations run on a fresh database and on one Django created (see DjangoAdoption).
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<QuestionnaireType> QuestionnaireTypes => Set<QuestionnaireType>();
    public DbSet<Questionnaire> Questionnaires => Set<Questionnaire>();
    public DbSet<BatteryType> BatteryTypes => Set<BatteryType>();
    public DbSet<Battery> Batteries => Set<Battery>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<QuestionnaireType>(e =>
        {
            e.ToTable("questionnaires_questionnairetype");
            e.HasKey(x => x.Id).HasName("questionnaires_questionnairetype_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.OwnerId).HasColumnName("owner_id");
            e.Property(x => x.Title).HasColumnName("title").HasMaxLength(255);
            e.Property(x => x.QuestionnaireJson).HasColumnName("questionnaire_json").HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(x => x.OwnerId).HasDatabaseName("questionnaires_questionnairetype_owner_id_33ca2bd1");
        });

        b.Entity<BatteryType>(e =>
        {
            e.ToTable("questionnaires_batterytype");
            e.HasKey(x => x.Id).HasName("questionnaires_batterytype_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.OwnerId).HasColumnName("owner_id");
            e.Property(x => x.Title).HasColumnName("title").HasMaxLength(255);
            e.Property(x => x.Description).HasColumnName("description");
            e.Property(x => x.QuestionnaireTypeIds).HasColumnName("questionnaire_type_ids").HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(x => x.OwnerId).HasDatabaseName("questionnaires_batterytype_owner_id_37d17dd4");
        });

        b.Entity<Battery>(e =>
        {
            e.ToTable("questionnaires_battery");
            e.HasKey(x => x.Id).HasName("questionnaires_battery_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.BatteryTypeId).HasColumnName("battery_type_id");
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(255);
            e.Property(x => x.ShareToken).HasColumnName("share_token");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasAlternateKey(x => x.ShareToken).HasName("questionnaires_battery_share_token_key");
            e.HasIndex(x => x.BatteryTypeId).HasDatabaseName("questionnaires_battery_battery_type_id_8895d766");
            e.HasOne(x => x.BatteryType).WithMany()
                .HasForeignKey(x => x.BatteryTypeId)
                .HasConstraintName("questionnaires_batte_battery_type_id_8895d766_fk_questionn")
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Questionnaire>(e =>
        {
            e.ToTable("questionnaires_questionnaire", t =>
                t.HasCheckConstraint("questionnaires_questionnaire_battery_order_check", "battery_order >= 0"));
            e.HasKey(x => x.Id).HasName("questionnaires_questionnaire_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.QuestionnaireTypeId).HasColumnName("questionnaire_type_id");
            e.Property(x => x.BatteryId).HasColumnName("battery_id");
            e.Property(x => x.BatteryOrder).HasColumnName("battery_order");
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(255);
            e.Property(x => x.ShareToken).HasColumnName("share_token");
            e.Property(x => x.AnswersJson).HasColumnName("answers_json").HasColumnType("jsonb");
            e.Property(x => x.QuestionnaireJsonSnapshot).HasColumnName("questionnaire_json_snapshot").HasColumnType("jsonb");
            e.Property(x => x.MetricsJson).HasColumnName("metrics_json").HasColumnType("jsonb");
            e.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasAlternateKey(x => x.ShareToken).HasName("questionnaires_questionnaire_share_token_key");
            e.HasIndex(x => x.QuestionnaireTypeId).HasDatabaseName("questionnaires_questionnaire_questionnaire_type_id_4709d858");
            e.HasIndex(x => x.BatteryId).HasDatabaseName("questionnaires_questionnaire_battery_id_fb04baeb");
            e.HasOne(x => x.QuestionnaireType).WithMany()
                .HasForeignKey(x => x.QuestionnaireTypeId)
                .HasConstraintName("questionnaires_quest_questionnaire_type_i_4709d858_fk_questionn")
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Battery).WithMany(x => x.Questionnaires)
                .HasForeignKey(x => x.BatteryId)
                .HasConstraintName("questionnaires_quest_battery_id_fb04baeb_fk_questionn")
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
