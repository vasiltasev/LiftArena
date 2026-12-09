using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace LiftArena.SharedKernel.Web;

/// <summary>
/// Endpoint filter: runs before the handler, finds the <typeparamref name="TRequest"/> argument, validates it with
/// its FluentValidation validator and short-circuits with a 400 ValidationProblem. The <c>errors</c> dictionary holds
/// error codes (not English text) so the apps can translate them.
/// </summary>
public sealed class ValidationFilter<TRequest> : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var validator = context.HttpContext.RequestServices.GetService<IValidator<TRequest>>();
        var request = context.Arguments.OfType<TRequest>().FirstOrDefault();
        if (validator is null || request is null)
        {
            return await next(context);
        }

        var result = await validator.ValidateAsync(request, context.HttpContext.RequestAborted);
        if (result.IsValid)
        {
            return await next(context);
        }

        var errors = result.Errors
            .GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorCode).Distinct().ToArray());

        return ValidationProblems.Of(errors);
    }
}

public static class ValidationProblems
{
    /// <summary>The 400 every validation failure answers with: field → error codes, <c>code: common.validation_failed</c>.</summary>
    public static ValidationProblem Of(IDictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(
            errors,
            title: "One or more fields are invalid.",
            extensions: new Dictionary<string, object?> { ["code"] = "common.validation_failed" });

    /// <summary>
    /// The same 400 for one field, as a <see cref="ProblemHttpResult"/>, for rules only the handler can check (does this
    /// location exist at this gym?), so handlers can keep <c>Results&lt;..., ProblemHttpResult&gt;</c>.
    /// </summary>
    public static ProblemHttpResult Field(string field, string code) =>
        TypedResults.Problem(new Microsoft.AspNetCore.Mvc.ValidationProblemDetails(new Dictionary<string, string[]> { [field] = [code] })
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more fields are invalid.",
            Extensions = { ["code"] = "common.validation_failed" },
        });
}

public static class ValidationFilterExtensions
{
    /// <summary>Adds <see cref="ValidationFilter{TRequest}"/> and documents the 400 response in OpenAPI.</summary>
    public static RouteHandlerBuilder WithValidation<TRequest>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<ValidationFilter<TRequest>>().ProducesValidationProblem();
}
