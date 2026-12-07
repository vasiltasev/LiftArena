using LiftArena.SharedKernel.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace LiftArena.Tenancy.Features.GetPublicGym;

internal static class GetPublicGymEndpoint
{
    /// <summary>GET /api/v1/public/gyms/{slug}: data for the public gym page.</summary>
    public static void Map(RouteGroupBuilder publicGroup) =>
        publicGroup.MapGet("/gyms/{slug}", HandleAsync)
            .WithName("GetPublicGym") // becomes the OpenAPI operationId → getPublicGym() in the TypeScript client
            .WithSummary("Get a gym's public page by its address")
            .WithValidation<GetPublicGymRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound);

    // The return type lists every possible response, so OpenAPI documents 200 and the problem response
    // without extra attributes, and the compiler stops us from returning anything else.
    private static async Task<Results<Ok<PublicGymResponse>, ProblemHttpResult>> HandleAsync(
        [AsParameters] GetPublicGymRequest request,
        GetPublicGymHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        return TypedResults.Ok(result.Value);
    }
}
