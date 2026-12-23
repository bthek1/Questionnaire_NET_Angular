using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;

namespace FormBuilder.Mobile.Core.ViewModels;

// The first screen: can the app reach both APIs at the chosen address? Debug builds may change it.
public sealed partial class HealthViewModel(Connections connections, ISettings settings, BuildInfo build) : ObservableObject
{
    public const string ServerKey = "server";

    public bool CanEditServer => build.AllowPlainHttp;

    [ObservableProperty]
    public partial string ServerText { get; set; } = settings.Get(ServerKey) ?? build.DefaultServer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    public bool HasError => Error is not null;

    [ObservableProperty]
    public partial string FormApi { get; set; } = "Not checked";

    [ObservableProperty]
    public partial string AuthApi { get; set; } = "Not checked";

    [RelayCommand]
    private async Task CheckAsync(CancellationToken cancel)
    {
        ServerAddress server;
        try
        {
            server = ServerAddress.Parse(ServerText, build.AllowPlainHttp);
        }
        catch (FormatException e)
        {
            Error = e.Message;
            return;
        }
        Error = null;
        settings.Set(ServerKey, server.ToString());
        var api = connections.Use(server);
        FormApi = AuthApi = "Checking...";
        FormApi = await Status(async () => (await api.Form.Api.Health.GetAsync(cancellationToken: cancel))?.Status);
        AuthApi = await Status(async () => (await api.Auth.Api.Auth.Health.GetAsync(cancellationToken: cancel))?.Status);
    }

    private static async Task<string> Status(Func<Task<string?>> read)
    {
        try
        {
            return await read() ?? "No answer";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or Microsoft.Kiota.Abstractions.ApiException)
        {
            return $"Not reachable: {e.Message}";
        }
    }
}
