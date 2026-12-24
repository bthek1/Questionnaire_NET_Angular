using System.Text.Json;
using FormBuilder.Mobile.Core.Links;
using Microsoft.Kiota.Abstractions;

namespace FormBuilder.Mobile.Core.Api;

// A refused request with the text of the server, ready to show. The generated clients drop the
// body of a status that is not in the OpenAPI document, and a failed sign-in is one of those.
public sealed class ApiError(string message, int status) : Exception(message)
{
    public int Status { get; } = status;

    public static string Describe(Exception e) => e is ApiError ? e.Message : OpenLinkViewModel.Unreachable;

    // What a call can throw when the server refuses it or does not answer.
    public static bool IsExpected(Exception e) =>
        e is ApiError or HttpRequestException or ApiException or OperationCanceledException or JsonException or IOException;
}

// The errors of the API: RFC 9457 problems.
public sealed record Problem(string? Type, string? Detail, Dictionary<string, string[]>? Errors)
{
    public const string SessionExpired = "/problems/session-expired";
    public const string SettingUp = "/problems/setting-up";

    // problemMessage() in the web app: the detail, else the first message of a validation problem.
    public string? Message => !string.IsNullOrEmpty(Detail) ? Detail : Errors?.Values.FirstOrDefault(m => m.Length > 0)?[0];

    // Null when the body is no problem. Leaves the content readable for the caller.
    public static async Task<Problem?> ReadAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        await response.Content.LoadIntoBufferAsync(cancel).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<Problem>(text, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
