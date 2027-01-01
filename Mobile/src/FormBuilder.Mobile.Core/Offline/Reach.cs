using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Offline;

public static class Reach
{
    // A phone can have Wi-Fi and still not reach the server, and then nothing fails for a long time.
    // With a saved copy, nobody has to wait longer than this.
    public static TimeSpan Patience { get; internal set; } = TimeSpan.FromSeconds(5);

    // No answer, or one from a proxy whose server is down.
    public static bool IsLost(Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } status } => IsLost((int)status),
        HttpRequestException or OperationCanceledException or TimeoutException => true,
        ApiException api => IsLost(api.ResponseStatusCode),
        _ => false,
    };

    public static bool IsLost(int status) => status is 502 or 503 or 504;
}
