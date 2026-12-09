using LiftArena.SharedKernel.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace LiftArena.SharedKernel.Web;

/// <summary>Turns a domain <see cref="Error"/> into an RFC 7807 ProblemDetails response with its <c>code</c>.</summary>
public static class ErrorResults
{
    public static ProblemHttpResult ToProblem(this Error error) => error.ToProblem(StatusFor(error));

    /// <summary>With an explicit status, for the few cases the error type doesn't decide (e.g. 422).</summary>
    public static ProblemHttpResult ToProblem(this Error error, int status)
    {
        ArgumentNullException.ThrowIfNull(error);
        return TypedResults.Problem(
            detail: error.Message,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    private static int StatusFor(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
            ErrorType.PreconditionRequired => StatusCodes.Status428PreconditionRequired,
            ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status500InternalServerError,
        };
    }
}
