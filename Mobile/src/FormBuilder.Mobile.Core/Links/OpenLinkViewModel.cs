using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Accounts;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Links;

// Opens a pasted share link, or one the phone handed to the app (formbuilder://). A link that
// names its organisation opens at once: the next screen says "not found" itself, as on the web.
public sealed partial class OpenLinkViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator) : ObservableObject
{
    public const string NotALink = "This is not a share link.";
    public const string Unreachable = "Could not reach the server.";

    public static string NotFound(LinkKind kind) => kind == LinkKind.Battery ? "Battery not found." : "Form not found.";

    // The web's NotFoundHint: the API answers the same 404 for a private form as for a missing one.
    public static string NotFoundHint(LinkKind kind) =>
        $"The link may be invalid, or the {(kind == LinkKind.Battery ? "battery" : "form")} has been removed or is private.";

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string? Hint { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public bool HasError => Error is not null;

    [ObservableProperty]
    public partial bool CanSignIn { get; private set; }

    private readonly SignInReturn _signIn = new(navigator, connections.Session);

    [RelayCommand]
    private Task SignInAsync() => _signIn.AskAsync();

    // The screen shows again.
    [RelayCommand]
    private Task ReturnAsync() => _signIn.Succeeded() ? OpenAsync() : Task.CompletedTask;

    [RelayCommand]
    private async Task OpenAsync()
    {
        if (IsBusy) return;
        Error = Hint = null;
        CanSignIn = false;
        if (ShareLinkText.Parse(Text) is not { } parsed)
        {
            Error = NotALink;
            return;
        }
        IsBusy = true;
        try
        {
            if (parsed is { Kind: LinkKind.FormList or LinkKind.BatteryList, Tenant: { } tenant })
            {
                await (parsed.Kind == LinkKind.FormList ? navigator.OpenFormListAsync(tenant) : navigator.OpenBatteryListAsync(tenant));
                return;
            }
            if ((parsed.Link ?? await FindAsync(parsed)) is not { } link) return;
            await (parsed.Kind == LinkKind.Battery ? navigator.OpenBatteryAsync(link) : navigator.OpenFormAsync(link, "Form"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    // An old link names no organisation; the API finds it, and only for someone who may open it.
    private async Task<ShareLink?> FindAsync(ParsedLink parsed)
    {
        try
        {
            var api = connections.Saved(settings, build);
            await api.Session.LoadAsync();
            var found = await api.Form.Api.ShareLinks[parsed.Token].GetAsync();
            if (found?.TenantId is { } tenant) return new ShareLink(tenant, parsed.Token);
        }
        catch (ApiException e) when (e.ResponseStatusCode == 404)
        {
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException or FormatException)
        {
            Error = Unreachable;
            return null;
        }
        Error = NotFound(parsed.Kind);
        Hint = NotFoundHint(parsed.Kind);
        CanSignIn = !connections.Session.IsSignedIn;
        return null;
    }
}
