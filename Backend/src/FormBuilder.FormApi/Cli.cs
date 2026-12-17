using FormBuilder.FormApi.Auth;
using FormBuilder.FormApi.Data;

namespace FormBuilder.FormApi;

// Commands that run instead of the web server: `dotnet run -- migrate`, `dotnet run -- split-auth`
// and `dotnet run -- create-user <email> [colleague]`. Null means "no command, start the server".
public static class Cli
{
    public static async Task<int?> RunAsync(string[] args, IServiceProvider services, TextReader input, TextWriter output)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (args.Contains("migrate"))
        {
            await AuthSetup.MigrateAsync(services, output);
            if (await SplitAuth.NotCopiedAsync(Database.ConnectionString(config), AuthSetup.ConnectionString(config)))
            {
                // Started like this, the API would have no users, and nobody could sign in.
                output.WriteLine("The users are still only in the catalog. Copy them first: just net-split-auth");
                return 1;
            }
            return await Database.MigrateAsync(services, output) ? 0 : 1;
        }

        if (args is ["split-auth"])
        {
            await AuthSetup.MigrateAsync(services, output);
            return await SplitAuth.RunAsync(Database.ConnectionString(config), AuthSetup.ConnectionString(config), output);
        }

        if (args is ["create-user", var email])
            return await UserCli.CreateUserAsync(services, email, null, input, output);

        if (args is ["create-user", var newEmail, var colleague])
            return await UserCli.CreateUserAsync(services, newEmail, colleague, input, output);

        return null;
    }
}
