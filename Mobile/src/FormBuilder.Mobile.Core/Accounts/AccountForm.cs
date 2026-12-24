using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Session;

namespace FormBuilder.Mobile.Core.Accounts;

// A form that checks its fields, sends them once, and shows the text of the server when it fails.
public abstract partial class AccountForm(Connections connections, ISettings settings, BuildInfo build) : ObservableObject
{
    protected ApiConnection Api => connections.Saved(settings, build);
    protected Api.Auth.Api.Auth.AuthRequestBuilder Auth => Api.Auth.Api.Auth;
    public UserSession Session => connections.Session;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubmitLabel), nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; protected set; }

    public bool HasError => Error is not null;

    // Sent; the form makes place for what comes next.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial bool IsDone { get; protected set; }

    public bool IsOpen => !IsDone;

    public string SubmitLabel => IsBusy ? BusyText : IdleText;

    protected abstract string IdleText { get; }
    protected abstract string BusyText { get; }
    protected abstract IReadOnlyList<FormField> Fields { get; }
    protected abstract Task SendAsync();

    [RelayCommand]
    private async Task SubmitAsync()
    {
        Error = null;
        IsDone = false;
        // Every field shows its message, not only the first wrong one.
        if (Fields.Count(f => !f.Check()) > 0) return;
        IsBusy = true;
        try
        {
            await SendAsync();
        }
        catch (Exception e) when (ApiError.IsExpected(e))
        {
            Error = ApiError.Describe(e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected async Task<bool> AllowsRegistrationAsync()
    {
        try
        {
            return (await Auth.Config.GetAsync())?.AllowRegistration == true;
        }
        catch (Exception e) when (ApiError.IsExpected(e))
        {
            return false;
        }
    }
}
