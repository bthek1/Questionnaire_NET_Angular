using Microsoft.AspNetCore.Http.HttpResults;

namespace FormBuilder.Api.Api;

// Every error is an RFC 9457 problem (application/problem+json). The frontend
// shows "detail", or the first message under "errors" for a validation problem.
public static class ApiResults
{
    public static ProblemHttpResult NotFound(string resource) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"{resource} not found.");

    // The same answer as the fallback policy gives, for a handler that lets visitors in.
    public static ProblemHttpResult SignInRequired() =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);

    public static ProblemHttpResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);

    public static ProblemHttpResult BadRequest(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: detail);

    // Errors a handler finds after AddValidation() passed, such as a missing row.
    public static ValidationProblem Invalid(string field, params string[] messages) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = messages });
}
