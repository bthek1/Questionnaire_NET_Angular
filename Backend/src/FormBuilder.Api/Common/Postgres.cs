using Npgsql;

namespace FormBuilder.Common;

public static class Postgres
{
    // ConnectionStrings:{name}, or else the DB_* settings with `database`. Local defaults match
    // docker-compose.yml, so an API finds its database without extra setup.
    public static string ConnectionString(IConfiguration config, string name, string database) =>
        config.GetConnectionString(name) ?? new NpgsqlConnectionStringBuilder
        {
            Host = config["DB_HOST"] ?? "localhost",
            Port = int.Parse(config["DB_PORT"] ?? "5432"),
            Database = database,
            Username = config["DB_USER"] ?? "questionnaire_user",
            Password = config["DB_PASSWORD"] ?? "questionnaire_pass",
        }.ConnectionString;
}
