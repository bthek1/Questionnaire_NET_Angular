using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api;

// Commands that run instead of the web server: `dotnet run -- migrate` and
// `dotnet run -- create-user <email> [colleague]`. Null means "no command, start the server".
public static class Cli
{
    public static async Task<int?> RunAsync(string[] args, IServiceProvider services, TextReader input, TextWriter output)
    {
        if (args.Contains("migrate"))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await Database.MigrateAsync(db);
            if (await Database.OwnerlessReportAsync(db) is { } report) output.WriteLine(report);
            return 0;
        }

        if (args is ["create-user", var email])
            return await UserCli.CreateUserAsync(services, email, null, input, output);

        if (args is ["create-user", var newEmail, var colleague])
            return await UserCli.CreateUserAsync(services, newEmail, colleague, input, output);

        return null;
    }
}
