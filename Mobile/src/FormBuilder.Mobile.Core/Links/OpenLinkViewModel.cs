using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Links;

// Opens a pasted share link, or one the phone handed to the app (formbuilder://). A form link
// opens at once: the survey screen says "Form not found." itself, as the web's take page does.
public sealed partial class OpenLinkViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator) : ObservableObject
{
    public const string NotALink = "This is not a share link.";
    public const string NoBatteries = "This app cannot open batteries yet.";
    public const string NotFound = "Form not found.";
    // The web's NotFoundHint: the API answers the same 404 for a private form as for a missing one.
    public const string NotFoundHint = "The link may be invalid, or the form has been removed or is private.";
    public const string Unreachable = "Could not reach the server.";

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

    [RelayCommand]
    private async Task OpenAsync()
    {
        if (IsBusy) return;
        Error = Hint = null;
        if (ShareLinkText.Parse(Text) is not { } parsed)
        {
            Error = NotALink;
            return;
        }
        if (parsed.Kind == LinkKind.Battery)
        {
            Error = NoBatteries;
            return;
        }
        IsBusy = true;
        try
        {
            if ((parsed.Link ?? await FindAsync(parsed.Token)) is { } link) await navigator.OpenFormAsync(link, "Form");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // An old link names no organisation; the API finds it, and only for someone who may open it.
    private async Task<ShareLink?> FindAsync(Guid token)
    {
        try
        {
            var found = await connections.Saved(settings, build).Form.Api.ShareLinks[token].GetAsync();
            if (found?.TenantId is { } tenant) return new ShareLink(tenant, token);
        }
        catch (ApiException e) when (e.ResponseStatusCode == 404)
        {
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException or FormatException)
        {
            Error = Unreachable;
            return null;
        }
        Error = NotFound;
        Hint = NotFoundHint;
        return null;
    }
}
