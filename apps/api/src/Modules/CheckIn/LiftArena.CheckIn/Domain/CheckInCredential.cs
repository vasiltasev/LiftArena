using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.CheckIn.Domain;

/// <summary>
/// A person's QR credential at one gym (#40, ADR 0006). No secret here: it is derived from the master key and
/// <see cref="CredentialVersion"/>. Bumping the version (lost phone) makes every older code invalid at once.
/// <see cref="LastUsedWindow"/> refuses a code that was already scanned (replay).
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

    /// <summary>
    /// The newest window a code of this person was scanned in; older and equal windows are refused. Claimed by CheckInGate
    /// with one atomic UPDATE, not through this object.
    /// </summary>
    public long LastUsedWindow { get; private set; }

    /// <summary>Postgres xmin (optimistic concurrency for resets).</summary>
    public uint Version { get; private set; }

    public static CheckInCredential Issue(Guid gymId, Guid gymUserId) => new(gymUserId, gymId);

    public void Reset() => CredentialVersion++;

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
