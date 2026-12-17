using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi;

// Commands that run instead of the web server: `dotnet run -- migrate` (the catalog, then every
// tenant). Null means "no command, start the server". The users and their commands are in AuthApi.
public static class Cli
{
    public static async Task<int?> RunAsync(string[] args, IServiceProvider services, TextReader input, TextWriter output)
    {
        if (args.Contains("migrate")) return await Database.MigrateAsync(services, output) ? 0 : 1;
        return null;
    }
}
