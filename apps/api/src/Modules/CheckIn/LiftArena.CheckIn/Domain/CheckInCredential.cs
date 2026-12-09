using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.CheckIn.Domain;

/// <summary>
/// A person's QR credential at one gym (#40, ADR 0006). No secret here: it is derived from the master key and
/// <see cref="CredentialVersion"/>. Bumping the version (lost phone) makes every older code invalid at once.
/// <see cref="LastUsedWindow"/> refuses a code that was already used (replay).
/// </summary>
internal sealed class CheckInCredential : Audited, ITenantScoped, SharedKernel.Persistence.IVersioned
{
    private CheckInCredential(Guid gymUserId, Guid gymId)
    {
        GymUserId = gymUserId;
        GymId = gymId;
    }

    public Guid GymUserId { get; private set; }

    public Guid GymId { get; private set; }

    public int CredentialVersion { get; private set; } = 1;

    /// <summary>The newest window a code of this person was accepted for; older and equal windows are refused.</summary>
    public long LastUsedWindow { get; private set; }

    /// <summary>Postgres xmin: two scans of the same code at the same moment can't both pass (the second save fails).</summary>
    public uint Version { get; private set; }

    public static CheckInCredential Issue(Guid gymId, Guid gymUserId) => new(gymUserId, gymId);

    public void Reset() => CredentialVersion++;

    /// <summary>Marks a code's window as used; false if it (or a newer one) was used before.</summary>
    public bool TryUse(long window)
    {
        if (window <= LastUsedWindow)
        {
            return false;
        }

        LastUsedWindow = window;
        return true;
    }
}

internal sealed class CheckInOptions
{
    public const string Section = "CheckIn";

    /// <summary>
    /// Derives every member's QR secret. Kept in Key Vault in Azure (#12). Changing it invalidates every code, so plan a
    /// rotation as a versioned key (ADR 0006).
    /// </summary>
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.MinLength(32)]
    public string MasterKey { get; set; } = string.Empty;

    public byte[] MasterKeyBytes => System.Text.Encoding.UTF8.GetBytes(MasterKey);
}
