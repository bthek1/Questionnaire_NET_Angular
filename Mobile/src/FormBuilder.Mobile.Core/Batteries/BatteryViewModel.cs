using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Accounts;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Bridge;
using FormBuilder.Mobile.Core.Links;
using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Batteries;

// The web's take-battery page: the first form that is not submitted, one at a time, then "All
// done!". It loads the battery again after each form, so forms that others submit are skipped.
public sealed partial class BatteryViewModel(Connections connections, ISettings settings, BuildInfo build, INavigator navigator) : ObservableObject
{
    private ShareLink? _battery;

    [ObservableProperty]
    public partial string Title { get; set; } = "Battery";

    // The form to answer now.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSlot))]
    public partial ShareLink? Slot { get; set; }

    [ObservableProperty]
    public partial string Progress { get; set; } = "";

    [ObservableProperty]
    public partial string SlotName { get; set; } = "";

    [ObservableProperty]
    public partial bool IsDone { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(HasSlot))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string? Hint { get; set; }

    [ObservableProperty]
    public partial bool CanRetry { get; set; }

    [ObservableProperty]
    public partial bool CanSignIn { get; private set; }

    private readonly SignInReturn _signIn = new(navigator, connections.Session);

    [RelayCommand]
    private Task SignInAsync() => _signIn.AskAsync();

    // The screen shows again.
    [RelayCommand]
    private Task ReturnAsync() => _signIn.Succeeded() ? LoadAsync() : Task.CompletedTask;

    public bool HasError => Error is not null;
    public bool HasSlot => Slot is not null && Error is null;

    public Task OpenAsync(ShareLink battery)
    {
        _battery = battery;
        return LoadAsync();
    }

    // Also after each submitted form.
    [RelayCommand]
    private async Task LoadAsync()
    {
        if (_battery is not { } link) return;
        IsLoading = true;
        Error = Hint = null;
        CanRetry = CanSignIn = false;
        try
        {
            var api = connections.Saved(settings, build);
            await api.Session.LoadAsync();
            var battery = await api.Form.Api.Tenants[link.Tenant].Batteries.ByToken[link.Token].GetAsync();
            var slots = battery?.Forms ?? [];
            var open = slots.Where(s => s.SubmittedAt is null).OrderBy(s => s.Order ?? int.MaxValue).ToList();
            if (!string.IsNullOrEmpty(battery?.Name)) Title = battery.Name;
            Progress = $"Survey {slots.Count - open.Count + 1} of {slots.Count}";
            SlotName = open.FirstOrDefault()?.FormTypeName ?? "";
            Slot = open.FirstOrDefault()?.ShareToken is { } token ? new ShareLink(link.Tenant, token) : null;
            IsDone = open.Count == 0;
        }
        catch (ApiException e) when (e.ResponseStatusCode == 404)
        {
            Error = OpenLinkViewModel.NotFound(LinkKind.Battery);
            Hint = OpenLinkViewModel.NotFoundHint(LinkKind.Battery);
            CanSignIn = !connections.Session.IsSignedIn;
        }
        catch (Exception e) when (e is HttpRequestException or ApiException or TaskCanceledException or FormatException)
        {
            Error = OpenLinkViewModel.Unreachable;
            CanRetry = true;
        }
        finally
        {
            IsLoading = false;
        }
    }
}
