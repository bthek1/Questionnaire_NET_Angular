namespace FormBuilder.AuthApi;

// AuthApi (issue #23): sign-in, accounts, organisations, permissions and every email. It signs the
// access tokens that FormApi checks. The proxy sends it every URL under /api/auth.
// A named class, not top-level statements: the tests start both APIs, and the Program classes of
// two top-level programs would clash.
public sealed class AuthProgram
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Host.UseAutofac(new AuthModule(builder.Configuration));

        builder.Services.AddApiDefaults(builder.Configuration);
        builder.Services.AddApiControllers()
            .Without<DevMailboxController>(when: !DevMailbox.Enabled(builder.Environment, builder.Configuration));
        builder.Services.AddOpenApi(o => o
            .AddDocumentTransformer(ApiJson.SortDocument)
            .AddSchemaTransformer(ApiJson.DescribeJsonElement)
            .AddOperationTransformer(ApiJson.CamelCaseQueryNames));
        builder.Services.AddAppAuth(builder.Configuration, builder.Environment);

        var app = builder.Build();

        if (await Cli.RunAsync(args, app.Services, Console.In, Console.Out) is { } exitCode)
        {
            Environment.ExitCode = exitCode;
            return;
        }

        app.UseApiDefaults();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
        app.MapHealth(AccessToken.AuthPrefix + "/health", "AuthHealth");
        app.MapAuthEndpoints();
        app.MapControllers();

        await app.RunAsync();
    }
}
