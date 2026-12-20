using System.Diagnostics;
using FormBuilder.FormApi.Commands;
using Microsoft.AspNetCore.Http.HttpResults;

namespace FormBuilder.FormApi.Api;

/// <summary>
/// Maps a CommandResult to the Results union of an endpoint. Each endpoint keeps its own union,
/// because the OpenAPI document (and so schema.d.ts) is built from it. A case the union has no
/// room for is a handler bug and throws.
/// </summary>
public static class CommandHttp
{
    public static Results<TOk, ProblemHttpResult, ValidationProblem> ToHttp<T, TOk>(this CommandResult<T> result, Func<T, TOk> ok)
        where TOk : IResult => result switch
        {
            CommandResult<T>.Done done => ok(done.Value),
            CommandResult<T>.Invalid invalid => ToValidation(invalid),
            _ => ToProblem(result),
        };

    public static Results<TOk, ProblemHttpResult> ToHttpOrProblem<T, TOk>(this CommandResult<T> result, Func<T, TOk> ok)
        where TOk : IResult => result is CommandResult<T>.Done done ? ok(done.Value) : ToProblem(result);

    public static Results<TOk, ValidationProblem> ToHttpOrInvalid<T, TOk>(this CommandResult<T> result, Func<T, TOk> ok)
        where TOk : IResult => result switch
        {
            CommandResult<T>.Done done => ok(done.Value),
            CommandResult<T>.Invalid invalid => ToValidation(invalid),
            _ => throw Unexpected(result),
        };

    /// <summary>For an endpoint whose command cannot fail, such as CreateFormType.</summary>
    public static TOk OrThrow<T, TOk>(this CommandResult<T> result, Func<T, TOk> ok) where TOk : IResult =>
        result is CommandResult<T>.Done done ? ok(done.Value) : throw Unexpected(result);

    private static ValidationProblem ToValidation<T>(CommandResult<T>.Invalid invalid) =>
        ApiResults.Invalid(invalid.Field, invalid.Messages);

    private static ProblemHttpResult ToProblem<T>(CommandResult<T> result) => result switch
    {
        CommandResult<T>.NotFound notFound => ApiResults.NotFound(notFound.Resource),
        CommandResult<T>.Conflict conflict => ApiResults.Conflict(conflict.Detail),
        CommandResult<T>.BadRequest bad => ApiResults.BadRequest(bad.Detail),
        _ => throw Unexpected(result),
    };

    private static UnreachableException Unexpected<T>(CommandResult<T> result) =>
        new($"The endpoint does not declare the outcome '{result.Outcome}' of this command.");
}
