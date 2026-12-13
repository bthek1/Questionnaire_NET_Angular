using FormBuilder.Api.Auth;
using FormBuilder.Api.Data;

namespace FormBuilder.Api;

// Commands that run instead of the web server: `dotnet run -- migrate` and
// `dotnet run -- create-user <email> [colleague]` and `dotnet run -- split-tenants [source]`. Null means "no command, start the server".
public static class Cli
{
    public static async Task<int?> RunAsync(string[] args, IServiceProvider services, TextReader input, TextWriter output)
    {
        if (args.Contains("migrate"))
        {
            if (Database.IsSplit(services.GetRequiredService<IConfiguration>()))
                return await Database.MigrateSplitAsync(services, output) ? 0 : 1;
            using var scope = services.CreateScope();
            await Database.MigrateAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
            if (await Database.OwnerlessReportAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>()) is { } report) output.WriteLine(report);
            return 0;
        }

        if (args is ["create-user", var email])
            return await UserCli.CreateUserAsync(services, email, null, input, output);

        if (args is ["create-user", var newEmail, var colleague])
            return await UserCli.CreateUserAsync(services, newEmail, colleague, input, output);

        if (args is ["split-tenants", .. var rest])
            return await TenantSplit.RunAsync(services, rest.FirstOrDefault(), output);

        return null;
    }
}
