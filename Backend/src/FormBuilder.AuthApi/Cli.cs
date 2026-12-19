namespace FormBuilder.AuthApi;

// Commands that run instead of the web server: `dotnet run -- migrate` and
// `dotnet run -- create-user <email> [colleague]`. Null means "no command, start the server".
public static class Cli
{
    public static async Task<int?> RunAsync(string[] args, IServiceProvider services, TextReader input, TextWriter output)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (args.Contains("migrate"))
        {
            await AuthSetup.MigrateAsync(services, output);
            if (await OldCatalogUsers.NotCopiedAsync(OldCatalogUsers.CatalogConnectionString(config), AuthSetup.ConnectionString(config)))
            {
                // Started like this, the API would have no users, and FormApi's migrate would drop them.
                output.WriteLine("The users are still only in the catalog. Copy them first with `just net-split-auth` of commit a6b5328 (issue #23).");
                return 1;
            }
            return 0;
        }

        if (args is ["create-user", var email])
            return await UserCli.CreateUserAsync(services, email, null, input, output);

        if (args is ["create-user", var newEmail, var colleague])
            return await UserCli.CreateUserAsync(services, newEmail, colleague, input, output);

        return null;
    }
}
