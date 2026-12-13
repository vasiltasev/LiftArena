using LiftArena.SharedKernel.Domain;
using LiftArena.SharedKernel.Tenancy;

namespace LiftArena.Scheduling.Domain;

/// <param name="ServiceId">The Class service whose allowance a booking spends ("Group classes", "Reformer pilates").</param>
/// <param name="Color">Calendar colour, #RRGGBB. Decoration only: status is always shown with text (DESIGN.md).</param>
/// <param name="DefaultMinParticipants">Null = the class always runs (minimum group size, #49).</param>
internal sealed record ClassTypeSettings(
    string Name, string? Description, Guid ServiceId, string Color, int DefaultDurationMinutes, int DefaultCapacity, int? DefaultMinParticipants);

/// <summary>
/// What a class is (#120): "Spin", "Pilates". Schedules (#122) repeat it at set times and copy its defaults; members see
/// its name, picture and description. Tied to one Class service, so it's clear which offer covers it. Archived, never
/// deleted: past sessions keep pointing at it.
/// </summary>
internal sealed class ClassType : Entity, ITenantScoped
{
    private ClassType(Guid gymId, string name, string color)
    {
        GymId = gymId;
        Name = name;
        Color = color;
    }

    public Guid GymId { get; private set; }

    public Guid ServiceId { get; private set; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public string Color { get; private set; }

    /// <summary>File name in the public branding container, or null.</summary>
    public string? ImageBlob { get; private set; }

    public int DefaultDurationMinutes { get; private set; }

    public int DefaultCapacity { get; private set; }

    public int? DefaultMinParticipants { get; private set; }

    public bool IsActive { get; private set; } = true;

    public static ClassType Create(Guid gymId, ClassTypeSettings settings)
    {
        var type = new ClassType(gymId, settings.Name.Trim(), settings.Color);
        type.Change(settings);
        return type;
    }

    public void Change(ClassTypeSettings settings)
    {
        Name = settings.Name.Trim();
        Description = string.IsNullOrWhiteSpace(settings.Description) ? null : settings.Description.Trim();
        ServiceId = settings.ServiceId;
        Color = settings.Color.ToUpperInvariant();
        DefaultDurationMinutes = settings.DefaultDurationMinutes;
        DefaultCapacity = settings.DefaultCapacity;
        DefaultMinParticipants = settings.DefaultMinParticipants;
    }

    /// <returns>The previous image, to delete once the change is saved.</returns>
    public string? ReplaceImage(string? blob)
    {
        var previous = ImageBlob;
        ImageBlob = blob;
        return previous;
    }

    public void Archive() => IsActive = false;

    public void Restore() => IsActive = true;
}
