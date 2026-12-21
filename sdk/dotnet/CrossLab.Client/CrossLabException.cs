using System.Net;

namespace CrossLab.Client;

/// <summary>Anything that goes wrong when talking to CrossLab. Catch a derived type to handle one kind of problem.</summary>
public class CrossLabException : Exception
{
    public CrossLabException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>CrossLab could not be reached, or the request took too long.</summary>
public sealed class CrossLabConnectionException(string message, Exception? innerException = null) : CrossLabException(message, innerException);

/// <summary>A session ended or failed before it could be used, or was not ready in time.</summary>
public sealed class CrossLabSessionException(string message, Contracts.Sessions.SessionDto session) : CrossLabException(message)
{
    /// <summary>The session as it was last seen, with its state and failure reason.</summary>
    public Contracts.Sessions.SessionDto Session { get; } = session;
}

/// <summary>CrossLab answered with an error.</summary>
public class CrossLabApiException : CrossLabException
{
    internal CrossLabApiException(ApiProblem problem)
        : base(problem.Message) =>
        (StatusCode, Errors, TraceId) = (problem.StatusCode, problem.Errors, problem.TraceId);

    public HttpStatusCode StatusCode { get; }

    /// <summary>What is wrong with each field of the request. Empty unless the status is 400.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    /// <summary>Finds the request in the server's log.</summary>
    public string? TraceId { get; }

    internal static CrossLabApiException Create(ApiProblem problem) => problem.StatusCode switch
    {
        HttpStatusCode.BadRequest => new CrossLabValidationException(problem),
        HttpStatusCode.Unauthorized => new CrossLabAuthenticationException(problem),
        HttpStatusCode.Forbidden => new CrossLabPermissionException(problem),
        HttpStatusCode.NotFound => new CrossLabNotFoundException(problem),
        HttpStatusCode.Conflict => new CrossLabConflictException(problem),
        HttpStatusCode.TooManyRequests => new CrossLabRateLimitException(problem),
        _ => new CrossLabApiException(problem),
    };
}

/// <summary>The request is not valid; see <see cref="CrossLabApiException.Errors"/>.</summary>
public sealed class CrossLabValidationException : CrossLabApiException
{
    internal CrossLabValidationException(ApiProblem problem)
        : base(problem)
    {
    }
}

/// <summary>There is no valid credential: the key is wrong, revoked or expired, or the sign-in has ended.</summary>
public sealed class CrossLabAuthenticationException : CrossLabApiException
{
    internal CrossLabAuthenticationException(ApiProblem problem)
        : base(problem)
    {
    }
}

/// <summary>The credential is valid but lacks the permission or scope.</summary>
public sealed class CrossLabPermissionException : CrossLabApiException
{
    internal CrossLabPermissionException(ApiProblem problem)
        : base(problem)
    {
    }
}

/// <summary>It does not exist, or this credential may not see it.</summary>
public sealed class CrossLabNotFoundException : CrossLabApiException
{
    internal CrossLabNotFoundException(ApiProblem problem)
        : base(problem)
    {
    }
}

/// <summary>The current state does not allow the change.</summary>
public sealed class CrossLabConflictException : CrossLabApiException
{
    internal CrossLabConflictException(ApiProblem problem)
        : base(problem)
    {
    }
}

/// <summary>Too many requests, or a limit on sessions is reached.</summary>
public sealed class CrossLabRateLimitException : CrossLabApiException
{
    internal CrossLabRateLimitException(ApiProblem problem)
        : base(problem) => RetryAfter = problem.RetryAfter;

    /// <summary>How long to wait, if CrossLab said so.</summary>
    public TimeSpan? RetryAfter { get; }
}

internal sealed record ApiProblem(
    HttpStatusCode StatusCode, string Message, IReadOnlyDictionary<string, string[]> Errors, string? TraceId, TimeSpan? RetryAfter);
