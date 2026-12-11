using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using FormBuilder.Api.Data;

namespace FormBuilder.Api.Auth;

// `dotnet run -- create-user <email>` (just net-create-user). Makes accounts when
// Auth:AllowRegistration is off. The password is the first line of stdin, never an
// argument, so it stays out of shell history and the process list. The just recipe
// reads it with `read -s`, so it is not echoed.
public static class UserCli
{
    public static async Task<int> CreateUserAsync(IServiceProvider services, string email, TextReader input, TextWriter output)
    {
        if (!new EmailAddressAttribute().IsValid(email))
        {
            output.WriteLine($"'{email}' is not an email address.");
            return 1;
        }

        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        // The admin running the command vouches for the address. Identity sends
        // password reset codes only to confirmed addresses.
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        var result = await users.CreateAsync(user, await input.ReadLineAsync() ?? "");
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) output.WriteLine(error.Description);
            return 1;
        }

        output.WriteLine($"Created {email}.");
        return 0;
    }
}
