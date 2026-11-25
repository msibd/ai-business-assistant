namespace MSI.AI.BusinessAssistant.Application.Common;

public enum ErrorType
{
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
}

/// <summary>An expected failure of a use case. <see cref="Code"/> is stable and safe to show to clients.</summary>
public sealed record Error(ErrorType Type, string Code, string Message, string? Field = null)
{
    public static Error Validation(string code, string message, string? field = null) =>
        new(ErrorType.Validation, code, message, field);

    public static Error NotFound(string code = "not_found", string message = "The resource was not found.") =>
        new(ErrorType.NotFound, code, message);

    public static Error Forbidden(string code = "forbidden", string message = "You do not have permission to do this.") =>
        new(ErrorType.Forbidden, code, message);

    public static Error Unauthorized(string code, string message) => new(ErrorType.Unauthorized, code, message);

    public static Error Conflict(string code, string message, string? field = null) =>
        new(ErrorType.Conflict, code, message, field);
}

public class Result
{
    protected Result(IReadOnlyList<Error> errors) => Errors = errors;

    public IReadOnlyList<Error> Errors { get; }

    public bool IsSuccess => Errors.Count == 0;

    public Error FirstError => Errors[0];

    public static Result Success() => new([]);

    public static Result Failure(Error error) => new([error]);

    public static Result Failure(IReadOnlyList<Error> errors) => new(errors);

    public static implicit operator Result(Error error) => Failure(error);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value) : base([]) => _value = value;

    private Result(IReadOnlyList<Error> errors) : base(errors)
    {
    }

    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("Result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error error) => new([error]);

    public static new Result<T> Failure(IReadOnlyList<Error> errors) => new(errors);

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
