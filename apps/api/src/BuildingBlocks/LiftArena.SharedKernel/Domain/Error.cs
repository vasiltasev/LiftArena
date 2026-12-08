namespace LiftArena.SharedKernel.Domain;

/// <summary>What kind of failure an <see cref="Error"/> is; decides the HTTP status code.</summary>
public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    Forbidden,
    Unauthorized,
    Failure,

    /// <summary>412: the If-Match ETag is stale (someone saved in between).</summary>
    PreconditionFailed,

    /// <summary>428: an edit of versioned data came without If-Match.</summary>
    PreconditionRequired,

    /// <summary>429: too many attempts; the endpoint adds a Retry-After header.</summary>
    TooManyRequests,
}

/// <summary>
/// An expected business failure. <see cref="Code"/> is machine-readable and namespaced by module
/// (<c>scheduling.class_full</c>); the apps translate it. <see cref="Message"/> is for developers and logs.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type)
{
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    public static Error Unauthorized(string code, string message) => new(code, message, ErrorType.Unauthorized);

    public static Error Failure(string code, string message) => new(code, message, ErrorType.Failure);

    public static Error TooManyRequests(string code, string message) => new(code, message, ErrorType.TooManyRequests);
}
