using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Core.Accounts;

// "If it belongs to your organisation, sign in to open it" (the web's NotFoundHint). The API
// answers the same 404 for a private form as for a missing one, so the screen that asked for the
// sign-in tries again when it shows again.
public sealed class SignInReturn(INavigator navigator, UserSession session)
{
    public const string Hint = "If it belongs to your organisation, sign in to open it.";

    private bool _asked;

    public Task AskAsync()
    {
        _asked = true;
        return navigator.OpenSignInAsync(SignInScreen.SignIn);
    }

    // True once, after the person came back signed in.
    public bool Succeeded()
    {
        if (!_asked || !session.IsSignedIn) return false;
        _asked = false;
        return true;
    }
}
