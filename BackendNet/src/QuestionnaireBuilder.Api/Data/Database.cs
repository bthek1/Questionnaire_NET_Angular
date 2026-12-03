using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace QuestionnaireBuilder.Api.Data;

public static class Database
{
    // Same env vars and local defaults as the Django settings, so both backends
    // find the docker-compose database without extra setup.
    public static string ConnectionString(IConfiguration config) =>
        config.GetConnectionString("Default") ?? new NpgsqlConnectionStringBuilder
        {
            Host = config["DB_HOST"] ?? "localhost",
            Port = int.Parse(config["DB_PORT"] ?? "5432"),
            Database = config["DB_NAME"] ?? "questionnaire_db",
            Username = config["DB_USER"] ?? "questionnaire_user",
            Password = config["DB_PASSWORD"] ?? "questionnaire_pass",
        }.ConnectionString;

    public static async Task MigrateAsync(AppDbContext db, CancellationToken ct = default)
    {
        await DjangoAdoption.BaselineIfDjangoSchemaAsync(db, ct);
        await db.Database.MigrateAsync(ct);
    }
}

// A database built by Django already has the tables that the Initial migration
// creates. Record Initial as applied so EF continues from there; the next
// migration then adds the ON DELETE rules Django left to the ORM.
public static class DjangoAdoption
{
    public const string InitialMigrationId = "20261202131628_Initial";

    public static async Task<bool> BaselineIfDjangoSchemaAsync(AppDbContext db, CancellationToken ct = default)
    {
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using var check = new NpgsqlCommand(
                "select to_regclass('public.questionnaires_questionnairetype') is not null, " +
                "to_regclass('public.\"__EFMigrationsHistory\"') is not null", conn);
            await using var reader = await check.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            var hasDjangoTables = reader.GetBoolean(0);
            var hasHistory = reader.GetBoolean(1);
            await reader.CloseAsync();
            if (!hasDjangoTables || hasHistory) return false;

            var productVersion = typeof(DbContext).Assembly
                .GetName().Version!.ToString(3);
            await using var baseline = new NpgsqlCommand(
                """
                CREATE TABLE "__EFMigrationsHistory" (
                    "MigrationId" character varying(150) NOT NULL,
                    "ProductVersion" character varying(32) NOT NULL,
                    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId"));
                INSERT INTO "__EFMigrationsHistory" VALUES (@id, @version);
                """, conn);
            baseline.Parameters.AddWithValue("id", InitialMigrationId);
            baseline.Parameters.AddWithValue("version", productVersion);
            await baseline.ExecuteNonQueryAsync(ct);
            return true;
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }
    }
}
