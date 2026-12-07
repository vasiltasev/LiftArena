using LiftArena.SharedKernel.Domain;
using LiftArena.Tenancy.Domain;
using LiftArena.Tenancy.Persistence;

namespace LiftArena.Tenancy.Features.GetPublicGym;

/// <summary>
/// A plain class with one method per use case (no MediatR): easy to read, easy to test, dependencies visible in the
/// constructor. <see cref="TimeProvider"/> is injected instead of using DateTime.UtcNow, so tests can fix the time.
/// </summary>
internal sealed class GetPublicGymHandler(IGymStore gyms, TimeProvider clock)
{
    public async Task<Result<PublicGymResponse>> HandleAsync(GetPublicGymRequest request, CancellationToken cancellationToken)
    {
        var gym = await gyms.FindBySlugAsync(request.Slug, cancellationToken);
        if (gym is null || !gym.IsPubliclyVisible(clock.GetUtcNow()))
        {
            return TenancyErrors.GymNotFound;
        }

        return new PublicGymResponse(gym.Id, gym.Slug, gym.Name, gym.Tagline, gym.Status);
    }
}
