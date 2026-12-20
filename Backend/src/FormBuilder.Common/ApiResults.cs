using Microsoft.AspNetCore.Http.HttpResults;

namespace FormBuilder.Common;

// Every error is an RFC 9457 problem (application/problem+json). The frontend
// shows "detail", or the first message under "errors" for a validation problem.
public static class ApiResults
{
    public static ProblemHttpResult NotFound(string resource) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"{resource} not found.");

    // The app knows this type: it says "Setting up your organisation" and asks again (api/http.ts).
    public const string SettingUpType = "/problems/setting-up";

    public static ProblemHttpResult SettingUp() =>
        TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, type: SettingUpType,
            detail: "The organisation is being set up. Try again in a few seconds.");

    public static ProblemHttpResult SessionExpired() =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, type: AccessToken.ExpiredType,
            detail: "Your session has expired. Sign in again.");

    // FormApi has not loaded the keys of AuthApi yet. Visitors are not affected.
    public static ProblemHttpResult KeysMissing() =>
        TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            detail: "Sign-in cannot be checked right now. Try again in a minute.");

    public static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);

    public static ProblemHttpResult BadRequest(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: detail);

    // Errors a handler finds after the request attributes passed, such as a missing row.
    public static ValidationProblem Invalid(string field, params string[] messages) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = messages });
}
