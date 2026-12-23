using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FormBuilder.Mobile.Core.Api;
using FormBuilder.Mobile.Core.Live;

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

    [ObservableProperty]
    public partial string LiveCheck { get; set; } = "Not checked";

    // Debug builds: can the platform's HTTP stack hold the live stream open? Read only: it listens
    // to the first open public form and changes nothing.
    [RelayCommand]
    private async Task CheckLiveAsync(CancellationToken cancel)
    {
        if (connections.Current is not { } api)
        {
            LiveCheck = "Check the connection first";
            return;
        }
        LiveCheck = "Listening...";
        try
        {
            var page = await api.Form.Api.Public.Forms.GetAsync(c =>
            {
                c.QueryParameters.Status = "pending";
                c.QueryParameters.PageSize = 1;
            }, cancel);
            if (page?.Items?.FirstOrDefault(f => f.ShareToken is { } t && t != Guid.Empty && f.TenantId is not null) is not { } form)
            {
                LiveCheck = "No open public form to listen to";
                return;
            }
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            wait.CancelAfter(LiveTimeout);
            await foreach (var signal in FormSignals.ReadAsync(api.Http, FormSignals.StreamPath(form.TenantId!.Value, form.ShareToken!.Value), wait.Token))
            {
                LiveCheck = $"Live updates: seq {signal.Seq}";
                return;
            }
            LiveCheck = "The stream closed without a signal";
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            LiveCheck = $"No signal in {LiveTimeout.TotalSeconds:0} s";
        }
        catch (Exception e) when (e is HttpRequestException or Microsoft.Kiota.Abstractions.ApiException)
        {
            LiveCheck = $"Live updates failed: {e.Message}";
        }
    }

    internal static TimeSpan LiveTimeout { get; set; } = TimeSpan.FromSeconds(10);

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
