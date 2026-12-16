using Microsoft.EntityFrameworkCore;

namespace FormBuilder.Common;

public static class DbMigrations
{
    // Applies the pending migrations of a database, and says how many.
    public static async Task<string> ApplyAsync(DbContext db, CancellationToken ct)
    {
        // Asked of the history table, which a new database does not have.
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
        if (pending == 0) return "up to date";
        await db.Database.MigrateAsync(ct);
        return $"{pending} migration{(pending == 1 ? "" : "s")} applied";
    }
}
