using FluentValidation;
using LiftArena.Tenancy.Contracts;
using LiftArena.Tenancy.Domain;
using Microsoft.AspNetCore.Mvc;

namespace LiftArena.Tenancy.Features.GetPublicGym;

/// <summary>Bound with [AsParameters]: each property comes from a part of the request (here, the route).</summary>
internal sealed record GetPublicGymRequest([FromRoute] string Slug);

internal sealed record PublicGymResponse(Guid Id, string Slug, string Name, string? Tagline, GymStatus Status);

internal sealed class GetPublicGymValidator : AbstractValidator<GetPublicGymRequest>
{
    public GetPublicGymValidator() =>
        RuleFor(r => r.Slug)
            .Length(3, 50).WithErrorCode(TenancyErrors.SlugInvalid)
            .Matches("^[a-z0-9]+(-[a-z0-9]+)*$").WithErrorCode(TenancyErrors.SlugInvalid);
}
