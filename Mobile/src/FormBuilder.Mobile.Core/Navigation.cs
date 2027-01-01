using FormBuilder.Mobile.Core.Bridge;

namespace FormBuilder.Mobile.Core;

public enum SignInScreen { SignIn, Register, ForgotPassword, ResetPassword }

// Moves between screens; the app implements it with Shell routes.
public interface INavigator
{
    Task OpenFormAsync(ShareLink link, string title);
    Task OpenBatteryAsync(ShareLink link);
    // The answers that the server refused.
    Task OpenKeptAnswersAsync(Offline.UnsentRow row);

    // The public lists of one organisation.
    Task OpenFormListAsync(Guid tenant);
    Task OpenBatteryListAsync(Guid tenant);

    // On top of the current screen, or in place of the sign-in screen that is open now.
    Task OpenSignInAsync(SignInScreen screen, string email = "");
    // Back to the screen that asked for it.
    Task CloseSignInAsync();

    // Closes every open form and list of the other tabs, after the forms sent their last events.
    Task CloseFormsAsync();
}
