namespace LiftArena.ArchitectureTests;

/// <summary>
/// ADR 0001: a module talks to another module only through that module's <c>.Contracts</c>.
/// These rules look at compiled code (fields, parameters, method bodies, attributes), not at using directives.
/// </summary>
public class ModuleBoundaryTests
{
    [Theory]
    [MemberData(nameof(ModuleCatalog.ModuleData), MemberType = typeof(ModuleCatalog))]
    public void Module_depends_only_on_itself_SharedKernel_and_other_modules_Contracts(string module)
    {
        var violations = ModuleCatalog.TypesOf(AssemblyKind.ModuleImplementation, module)
            .SelectMany(type => type.Dependencies.Select(d => (From: type, To: d.Target)))
            .Where(d =>
            {
                var target = ModuleCatalog.Classify(d.To);
                return target.Kind == AssemblyKind.Host
                    || (target.Kind == AssemblyKind.ModuleImplementation && target.Module != module);
            })
            .ToList();

        violations.ShouldBeEmpty(
            $"Module '{module}' uses another module's implementation (or the Host). Use that module's .Contracts instead:"
            + Environment.NewLine + ModuleCatalog.Describe(violations));
    }

    [Theory]
    [MemberData(nameof(ModuleCatalog.ModuleData), MemberType = typeof(ModuleCatalog))]
    public void Contracts_do_not_depend_on_implementations_EF_Core_or_ASP_NET_Core(string module)
    {
        var violations = ModuleCatalog.TypesOf(AssemblyKind.ModuleContracts, module)
            .SelectMany(type => type.Dependencies.Select(d => (From: type, To: d.Target)))
            .Where(d =>
            {
                var target = ModuleCatalog.Classify(d.To);
                var ns = d.To.Namespace.FullName;
                return target.Kind is AssemblyKind.ModuleImplementation or AssemblyKind.Host
                    || ns.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                    || ns.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal);
            })
            .ToList();

        violations.ShouldBeEmpty(
            $"LiftArena.{module}.Contracts must stay plain interfaces and DTOs:"
            + Environment.NewLine + ModuleCatalog.Describe(violations));
    }

    [Fact]
    public void SharedKernel_does_not_depend_on_any_module_or_the_Host()
    {
        var violations = ModuleCatalog.TypesOf(AssemblyKind.SharedKernel)
            .SelectMany(type => type.Dependencies.Select(d => (From: type, To: d.Target)))
            .Where(d => ModuleCatalog.Classify(d.To).Kind
                is AssemblyKind.ModuleImplementation or AssemblyKind.ModuleContracts or AssemblyKind.Host)
            .ToList();

        violations.ShouldBeEmpty(
            "SharedKernel is the bottom layer and must not know about modules:"
            + Environment.NewLine + ModuleCatalog.Describe(violations));
    }
}
