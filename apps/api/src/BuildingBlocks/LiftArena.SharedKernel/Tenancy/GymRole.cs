namespace LiftArena.SharedKernel.Tenancy;

/// <summary>
/// A person's role at one gym (a person can be a trainer at one gym and a member at another). Permissions are decided
/// by policies in code, never by comparing roles in handlers. Platform admin is a flag on the user, not a gym role.
/// </summary>
public enum GymRole
{
    Owner,
    Manager,
    FrontDesk,
    Trainer,
    Specialist,
    Member,
}
