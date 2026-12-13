using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// `dotnet run -- create-user <email> [colleague]` (just net-create-user). With the email of a
// colleague, the new user joins their tenant; without, they get their own. Makes accounts when
// Auth:AllowRegistration is off, and gives the new user every form type and battery
// type that has no owner (rows made before accounts existed). The password is the first
// line of stdin, never an argument, so it stays out of shell history and the process list. The just recipe
// reads it with `read -s`, so it is not echoed.
public static class UserCli
{
    public static async Task<int> CreateUserAsync(IServiceProvider services, string email, string? colleague, TextReader input, TextWriter output)
    {
        if (!new EmailAddressAttribute().IsValid(email))
        {
            output.WriteLine($"'{email}' is not an email address.");
            return 1;
        }

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var tenant = Guid.Empty;
        if (colleague is not null)
        {
            if (await users.FindByEmailAsync(colleague) is not { } existing)
            {
                output.WriteLine($"No user has the email {colleague}, so {email} has no tenant to join.");
                return 1;
            }
            tenant = existing.TenantId;
        }

        // The admin running the command vouches for the address. Identity sends
        // password reset codes only to confirmed addresses.
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, TenantId = tenant };
        var result = await users.CreateAsync(user, await input.ReadLineAsync() ?? "");
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) output.WriteLine(error.Description);
            return 1;
        }

        var created = colleague is null ? $"Created {email}." : $"Created {email} in the tenant of {colleague}.";
        if (Database.IsSplit(services.GetRequiredService<IConfiguration>()))
        {
            output.WriteLine(created);
            try
            {
                await services.GetRequiredService<TenantProvisioner>().ProvisionAsync(user.TenantId);
                return 0;
            }
            catch (Exception e)
            {
                output.WriteLine($"The database of the tenant is not ready: {e.Message} The API tries again while it runs, and so does `just net-migrate`.");
                return 1;
            }
        }

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var types = await db.FormTypes.Where(x => x.TenantId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.TenantId, user.TenantId));
        var batteryTypes = await db.BatteryTypes.Where(x => x.TenantId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.TenantId, user.TenantId));

        output.WriteLine(created);
        if (types + batteryTypes > 0) output.WriteLine($"Claimed {types} form types and {batteryTypes} battery types that had no owner.");
        return 0;
    }
}
