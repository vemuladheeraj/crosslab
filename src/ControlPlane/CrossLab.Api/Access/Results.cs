using CrossLab.Application;
using CrossLab.Application.Abstractions;
using Microsoft.AspNetCore.Diagnostics;

namespace CrossLab.Api.Access;

/// <summary>Maps expected failures of the application layer to problem responses.</summary>
internal static class ResultExtensions
{
    public static IResult ToHttp<T>(this Result<T> result) =>
        result.Error is { } error ? error.ToHttp()
        : result.Value is Done ? TypedResults.NoContent()
        : TypedResults.Ok(result.Value);

    public static IResult ToHttp<T>(this Result<T> result, Func<T, string> location) =>
        result.Error is { } error ? error.ToHttp() : TypedResults.Created(location(result.Value!), result.Value);

    public static IResult ToHttp(this Error error) => error.Kind switch
    {
        ErrorKind.Invalid => TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [error.Field ?? "request"] = [error.Message] }, detail: error.Message),
        ErrorKind.NotFound => TypedResults.Problem(error.Message, statusCode: StatusCodes.Status404NotFound),
        ErrorKind.Forbidden => TypedResults.Problem(error.Message, statusCode: StatusCodes.Status403Forbidden),
        ErrorKind.Unauthorized => TypedResults.Problem(error.Message, statusCode: StatusCodes.Status401Unauthorized),
        ErrorKind.LimitReached => TypedResults.Problem(error.Message, statusCode: StatusCodes.Status429TooManyRequests),
        _ => TypedResults.Problem(error.Message, statusCode: StatusCodes.Status409Conflict),
    };
}

/// <summary>Two people changed the same thing at once: the second one is asked to look again.</summary>
internal sealed class ConflictExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not ConcurrencyConflictException)
        {
            return false;
        }

        await TypedResults.Problem(
            "Somebody else changed this at the same time. Reload and try again.",
            statusCode: StatusCodes.Status409Conflict).ExecuteAsync(httpContext);
        return true;
    }
}
