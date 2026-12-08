using Microsoft.AspNetCore.Builder;

namespace LiftArena.SharedKernel.Tenancy;

/// <summary>
/// Endpoint metadata: this change is allowed even while the gym is read-only (suspended, cancelled, trial ended). For
/// the few actions that get a gym out of that state, such as paying the platform subscription (Billing, #38).
/// </summary>
public sealed class AllowWhenGymReadOnly
{
    public static readonly AllowWhenGymReadOnly Instance = new();

    private AllowWhenGymReadOnly()
    {
    }
}

public static class AllowWhenGymReadOnlyExtensions
{
    public static TBuilder AllowWhenGymReadOnly<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(Tenancy.AllowWhenGymReadOnly.Instance);
}
