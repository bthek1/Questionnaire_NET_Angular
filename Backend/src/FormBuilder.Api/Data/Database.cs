using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FormBuilder.Api.Data;

public static class Database
{
    // Local defaults match docker-compose.yml, so the API finds the dev database
    // without extra setup.
    public static string ConnectionString(IConfiguration config) =>
        config.GetConnectionString("Default") ?? new NpgsqlConnectionStringBuilder
        {
            Host = config["DB_HOST"] ?? "localhost",
            Port = int.Parse(config["DB_PORT"] ?? "5432"),
            Database = config["DB_NAME"] ?? "questionnaire_db",
            Username = config["DB_USER"] ?? "questionnaire_user",
            Password = config["DB_PASSWORD"] ?? "questionnaire_pass",
        }.ConnectionString;

    // Rows from before accounts existed. Nobody sees them until create-user claims them.
    public static async Task<string?> OwnerlessReportAsync(TenantDbContext db, CancellationToken ct = default)
    {
        var types = await db.FormTypes.CountAsync(x => x.TenantId == null, ct);
        var batteryTypes = await db.BatteryTypes.CountAsync(x => x.TenantId == null, ct);
        return types + batteryTypes == 0
            ? null
            : $"{types} form types and {batteryTypes} battery types have no owner, so nobody can see them. " +
              "Run `just net-create-user <email>` to create a user who owns them.";
    }

    public static async Task MigrateAsync(AppDbContext db, CancellationToken ct = default)
    {
        await SnakeCaseHistoryColumnsAsync(db, ct);
        await db.Database.MigrateAsync(ct);
    }

    // UseSnakeCaseNamingConvention also applies to EF's history table, so EF reads
    // migration_id and product_version. Databases migrated before the convention
    // still have MigrationId and ProductVersion; rename them once.
    private static Task SnakeCaseHistoryColumnsAsync(AppDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM information_schema.columns
                           WHERE table_schema = current_schema()
                             AND table_name = '__EFMigrationsHistory' AND column_name = 'MigrationId') THEN
                    ALTER TABLE "__EFMigrationsHistory" RENAME COLUMN "MigrationId" TO migration_id;
                    ALTER TABLE "__EFMigrationsHistory" RENAME COLUMN "ProductVersion" TO product_version;
                END IF;
            END $$;
            """, ct);
}
