using ArchUnitNET.Domain;

namespace LiftArena.ArchitectureTests;

/// <summary>
/// Everything inside a module is <c>internal</c>, so the compiler already stops other modules from using it.
/// The one exception is <c>&lt;Module&gt;Module</c>, the static class the Host calls to register services and endpoints.
/// EF Core generates migrations as public classes; they are skipped (nothing calls them except EF).
/// </summary>
public class VisibilityTests
{
    [Theory]
    [MemberData(nameof(ModuleCatalog.ModuleData), MemberType = typeof(ModuleCatalog))]
    public void Module_implementation_types_are_internal_except_the_registration_class(string module)
    {
        var publicTypes = ModuleCatalog.TypesOf(AssemblyKind.ModuleImplementation, module)
            .Where(t => !t.IsNested && t.Visibility == Visibility.Public && t.Name != $"{module}Module")
            // EF generates public migration classes, and Razor always compiles components as public classes (so the
            // types of their parameters are public too). Both stay inside the module; nothing else may be public.
            .Where(t => !t.Namespace.FullName.EndsWith(".Persistence.Migrations", StringComparison.Ordinal))
            .Where(t => !t.Namespace.FullName.EndsWith(".Email.Templates", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToList();

        publicTypes.ShouldBeEmpty(
            $"Make these internal (only {module}Module may be public in LiftArena.{module}):"
            + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", publicTypes));
    }
}
