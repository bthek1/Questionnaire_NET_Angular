namespace FormBuilder.Api.Api;

// Every error is an RFC 9457 problem (application/problem+json). The frontend
// shows "detail", or the first message under "errors" for a validation problem.
public static class ApiResults
{
    public static IResult NotFound(string resource) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"{resource} not found.");

    public static IResult Conflict(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);

    public static IResult BadRequest(string detail) =>
        TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: detail);

    public static IResult Created<T>(T body) => Results.Json(body, statusCode: StatusCodes.Status201Created);
}
