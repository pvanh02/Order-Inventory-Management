namespace OrderInventory.Application.Common;

public class AppException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class UnauthorizedException(string message = "The user name or password is incorrect.")
    : AppException("unauthorized", message);

public sealed class ForbiddenException(string message = "This operation requires an administrator.")
    : AppException("forbidden", message);

public sealed class NotFoundException(string message = "The user was not found.")
    : AppException("not_found", message);

public sealed class ConflictException : AppException
{
    public ConflictException(string message = "The operation conflicts with the current state.") : base("conflict", message) { }
    public ConflictException(string code, string message) : base(code, message) { }
}

/// <summary>Request is well-formed but conflicts with what an earlier request under the same key asked for (422).</summary>
public sealed class UnprocessableException(string code, string message) : AppException(code, message);

/// <summary>Rate limit reached (429); <see cref="RetryAfter"/> becomes the Retry-After header.</summary>
public sealed class TooManyRequestsException(TimeSpan retryAfter)
    : AppException("too_many_attempts", "Too many login attempts. Try again later.")
{
    public TimeSpan RetryAfter { get; } = retryAfter;
}

public sealed class ValidationException(IReadOnlyDictionary<string, string[]> errors)
    : AppException("validation", "One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public sealed class CommitOutcomeUnknownException(int orderId)
    : AppException("commit_outcome_unknown", "The order commit outcome is unknown. Reconcile the order before submitting again.")
{
    public int OrderId { get; } = orderId;
}
