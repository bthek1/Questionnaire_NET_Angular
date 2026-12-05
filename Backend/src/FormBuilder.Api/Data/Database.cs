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

    public static Task MigrateAsync(AppDbContext db, CancellationToken ct = default) =>
        db.Database.MigrateAsync(ct);
}
