namespace CrossLab.Application;

public enum ErrorKind
{
    Invalid,
    NotFound,
    Forbidden,
    Unauthorized,
    Conflict,
    LimitReached,
}

/// <summary>An expected failure, worded for the person who made the request.</summary>
#pragma warning disable CA1716 // Only a reserved word in Visual Basic, which this solution does not use.
public sealed record Error(ErrorKind Kind, string Message, string? Field = null)
#pragma warning restore CA1716
{
    public static Error Invalid(string field, string message) => new(ErrorKind.Invalid, message, field);

    public static Error NotFound(string what) => new(ErrorKind.NotFound, $"{what} was not found.");

    public static Error Forbidden(string message) => new(ErrorKind.Forbidden, message);

    public static Error Conflict(string message) => new(ErrorKind.Conflict, message);
}

/// <summary>Either a value or an <see cref="Application.Error"/>.</summary>
public sealed class Result<T>
{
    private Result(T? value, Error? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public Error? Error { get; }

#pragma warning disable CA2225 // The constructor-like conversions are the API; named alternates add nothing.
    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(Error error) => new(default, error);
#pragma warning restore CA2225
}

public sealed record Done
{
    public static readonly Done Value = new();
}
