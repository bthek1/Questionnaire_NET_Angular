using CommunityToolkit.Mvvm.ComponentModel;

namespace FormBuilder.Mobile.Core.Offline;

// Whether the server answers, from the requests of the app itself. A phone can have Wi-Fi and still
// not reach the server, so the state of its network says little. Changes on background threads.
public sealed partial class ServerReach : ObservableObject
{
    [ObservableProperty]
    public partial bool IsLost { get; private set; }

    public void Report(bool isLost) => IsLost = isLost;

    // Cancels after this time once the server is lost. A request on a connection that has just died
    // gets no error, and would wait for its whole timeout.
    public IDisposable CancelWhenLost(CancellationTokenSource request, TimeSpan after)
    {
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (!IsLost) return;
            try
            {
                request.CancelAfter(after);
            }
            catch (ObjectDisposedException)
            {
                // It has just ended.
            }
        }
        PropertyChanged += OnChanged;
        return new Watch(() => PropertyChanged -= OnChanged);
    }

    private sealed class Watch(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}

internal sealed class ReachHandler(ServerReach reach, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        try
        {
            var response = await base.SendAsync(request, cancel).ConfigureAwait(false);
            // 503 is also the API's own answer, while an organisation is set up.
            reach.Report((int)response.StatusCode is 502 or 504);
            return response;
        }
        // A cancelled request says nothing here. Who gave up waiting for the server reports it.
        catch (HttpRequestException)
        {
            reach.Report(true);
            throw;
        }
    }
}
