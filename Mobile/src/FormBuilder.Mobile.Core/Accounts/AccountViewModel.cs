using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Api.Auth.Models;

namespace FormBuilder.Mobile.Core.Accounts;

// The web's account page without its organisation section, or the way to sign in. The form of the
// base class is the password change.
public sealed partial class AccountViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator)
    : AccountForm(connections, settings, build)
{
    public const string LoadFailed = "Could not load your account.";

    public FormField Current { get; } = FormField.Password("Enter your current password.");
    public FormField Next { get; } = FormField.NewPassword("Choose a new password.");
    public string PasswordHint { get; } = $"At least {FormField.MinPassword} characters.";

    // Null until known: the screen then shows neither the account nor the sign-in buttons.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn), nameof(IsSignedOut))]
    public partial string? Email { get; private set; }

    public bool IsSignedIn => !string.IsNullOrEmpty(Email);
    public bool IsSignedOut => Email == "";

    [ObservableProperty]
    public partial bool CanRegister { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsConfirmation), nameof(CanResend), nameof(ShowsResent))]
    public partial bool? IsConfirmed { get; private set; }

    public bool NeedsConfirmation => IsConfirmed == false;
    public bool CanResend => NeedsConfirmation && !IsResent;
    public bool ShowsResent => NeedsConfirmation && IsResent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResend), nameof(ShowsResent))]
    public partial bool IsResent { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    public partial string? LoadError { get; private set; }

    public bool HasLoadError => LoadError is not null;

    [ObservableProperty]
    public partial bool IsSigningOut { get; private set; }

    protected override string IdleText => "Change password";
    protected override string BusyText => "Saving\u2026";
    protected override IReadOnlyList<FormField> Fields => [Current, Next];

    // Each time the screen shows: the session may have ended, or the email been confirmed.
    [RelayCommand]
    private async Task LoadAsync()
    {
        _ = Api;
        LoadError = null;
        await Session.LoadAsync();
        if (Session.User is { } user)
        {
            if (Email != user.Email) Forget();
            Email = user.Email;
            try
            {
                IsConfirmed = (await Api.CallAsync(Auth.Manage.Info.ToGetRequestInformation(), InfoResponse.CreateFromDiscriminatorValue))?.IsEmailConfirmed;
            }
            catch (Exception e) when (ApiError.IsExpected(e))
            {
                if (Session.IsSignedIn) LoadError = LoadFailed;
            }
        }
        if (Session.IsSignedIn) return;
        Forget();
        Email = "";
        CanRegister = await AllowsRegistrationAsync();
    }

    [RelayCommand]
    private Task SignInAsync() => navigator.OpenSignInAsync(SignInScreen.SignIn);

    [RelayCommand]
    private Task RegisterAsync() => navigator.OpenSignInAsync(SignInScreen.Register);

    [RelayCommand]
    private async Task ResendAsync()
    {
        LoadError = null;
        try
        {
            await Api.CallAsync(Auth.ResendConfirmationEmail.ToPostRequestInformation(new() { Email = Email }));
            IsResent = true;
        }
        catch (Exception e) when (ApiError.IsExpected(e))
        {
            LoadError = ApiError.Describe(e);
        }
    }

    // Open forms close first: they still send their last events, a private one with the session.
    [RelayCommand]
    private async Task SignOutAsync()
    {
        IsSigningOut = true;
        try
        {
            await navigator.CloseFormsAsync();
            await Session.LogoutAsync();
        }
        finally
        {
            IsSigningOut = false;
        }
        await LoadAsync();
    }

    protected override async Task SendAsync()
    {
        try
        {
            await Api.CallAsync(Auth.Manage.Info.ToPostRequestInformation(new() { OldPassword = Current.Text, NewPassword = Next.Text }));
        }
        catch (ApiError e) when (e.Message == "Incorrect password.")
        {
            throw new ApiError("Your current password is wrong.", e.Status);
        }
        catch (ApiError) when (!Session.IsSignedIn)
        {
            await LoadAsync();
            return;
        }
        Current.Reset();
        Next.Reset();
        IsDone = true;
    }

    private void Forget()
    {
        Current.Reset();
        Next.Reset();
        Error = null;
        IsDone = IsResent = false;
        IsConfirmed = null;
    }
}
