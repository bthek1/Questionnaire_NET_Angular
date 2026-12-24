using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.Accounts;

// The web's four sign-in pages. One of them is open at a time, on top of the screen that asked
// for it, so closing it is the web's returnUrl.
public abstract partial class SignInForm(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : AccountForm(connections, settings, build)
{
    public FormField Email { get; } = FormField.Email();
    protected string Address => Email.Text.Trim();

    protected INavigator Navigator => navigator;

    [RelayCommand]
    private Task SignInAsync() => navigator.OpenSignInAsync(SignInScreen.SignIn, Address);

    [RelayCommand]
    private Task RegisterAsync() => navigator.OpenSignInAsync(SignInScreen.Register, Address);

    [RelayCommand]
    private Task ForgotPasswordAsync() => navigator.OpenSignInAsync(SignInScreen.ForgotPassword, Address);

    [RelayCommand]
    private Task ResetPasswordAsync() => navigator.OpenSignInAsync(SignInScreen.ResetPassword, Address);

    protected async Task EnterAsync(string password)
    {
        if (await Session.LoginAsync(Address, password) is null) throw new ApiError("Could not sign in. Try again.", 401);
        await navigator.CloseSignInAsync();
    }
}

public sealed partial class SignInViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : SignInForm(connections, settings, build, navigator)
{
    public FormField Password { get; } = FormField.Password("Enter your password.");

    [ObservableProperty]
    public partial bool CanRegister { get; private set; }

    protected override string IdleText => "Sign in";
    protected override string BusyText => "Signing in\u2026";
    protected override IReadOnlyList<FormField> Fields => [Email, Password];

    [RelayCommand]
    private async Task LoadAsync() => CanRegister = await AllowsRegistrationAsync();

    protected override Task SendAsync()
    {
        _ = Api;
        return EnterAsync(Password.Text);
    }
}

public sealed partial class RegisterViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : SignInForm(connections, settings, build, navigator)
{
    public FormField Password { get; } = FormField.NewPassword("Choose a password.");
    public string PasswordHint { get; } = $"At least {FormField.MinPassword} characters. A few words are easy to remember.";

    // Null until the server has said it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOn), nameof(IsOff))]
    public partial bool? Allowed { get; private set; }

    public bool IsOn => Allowed == true;
    public bool IsOff => Allowed == false;

    protected override string IdleText => "Create account";
    protected override string BusyText => "Creating account\u2026";
    protected override IReadOnlyList<FormField> Fields => [Email, Password];

    [RelayCommand]
    private async Task LoadAsync() => Allowed = await AllowsRegistrationAsync();

    // Then sign in with the same details.
    protected override async Task SendAsync()
    {
        await Api.CallAsync(Auth.Register.ToPostRequestInformation(new() { Email = Address, Password = Password.Text }));
        await EnterAsync(Password.Text);
    }
}

public sealed partial class ForgotPasswordViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : SignInForm(connections, settings, build, navigator)
{
    [ObservableProperty]
    public partial string SentText { get; private set; } = "";

    protected override string IdleText => "Send code";
    protected override string BusyText => "Sending\u2026";
    protected override IReadOnlyList<FormField> Fields => [Email];

    // Always succeeds: the API does not say whether the address has an account.
    protected override async Task SendAsync()
    {
        await Api.CallAsync(Auth.ForgotPassword.ToPostRequestInformation(new() { Email = Address }));
        SentText = $"If {Address} has an account with a confirmed email, a reset code is on its way.";
        IsDone = true;
    }
}

public sealed partial class ResetPasswordViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : SignInForm(connections, settings, build, navigator)
{
    public FormField Code { get; } = FormField.Required("Paste the code from the email.");
    public FormField Password { get; } = FormField.NewPassword("Choose a password.");
    public string PasswordHint { get; } = $"At least {FormField.MinPassword} characters.";

    protected override string IdleText => "Change password";
    protected override string BusyText => "Saving\u2026";
    protected override IReadOnlyList<FormField> Fields => [Email, Code, Password];

    protected override async Task SendAsync()
    {
        try
        {
            await Api.CallAsync(Auth.ResetPassword.ToPostRequestInformation(new() { Email = Address, ResetCode = Code.Text.Trim(), NewPassword = Password.Text }));
        }
        catch (ApiError e) when (e.Message == "Invalid token.")
        {
            throw new ApiError("That code is wrong or has expired.", e.Status);
        }
        IsDone = true;
    }
}
