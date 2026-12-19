using System.Diagnostics.CodeAnalysis;

namespace ObservabilityPlatform.Domain.Common;

/// <summary>The outcome of an operation that returns no value: success, or an expected <see cref="DomainError"/>.</summary>
public sealed class Result
{
    private static readonly Result SuccessResult = new(error: null);

    private Result(DomainError? error) => Error = error;

    public DomainError? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    public static Result Success() => SuccessResult;

    public static Result Failure(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static Result<T> Success<T>(T value) => new(value);

    public static Result<T> Failure<T>(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(error);
    }
}

/// <summary>The outcome of an operation that returns a value: the value, or an expected <see cref="DomainError"/>.</summary>
public sealed class Result<T>
{
    private readonly T? _value;

    internal Result(T value) => _value = value;

    internal Result(DomainError error) => Error = error;

    public DomainError? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    [MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Error is not null;

    /// <summary>The value of a successful result. Reading it from a failure is a programming error.</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"The operation failed ({Error.Code}); there is no value.");
}
