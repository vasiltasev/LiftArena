using System.Reflection;
using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using Assembly = System.Reflection.Assembly;

namespace LiftArena.ArchitectureTests;

/// <summary>What a LiftArena assembly is, decided by its name (the naming convention is the architecture).</summary>
internal enum AssemblyKind
{
    External,
    Host,
    SharedKernel,
    ModuleContracts,
    ModuleImplementation,
}

/// <summary>
/// Finds every LiftArena assembly reachable from the Host and loads them once into an ArchUnitNET model. A new module is picked up automatically: no test needs editing.
/// </summary>
internal static class ModuleCatalog
{
    private const string Prefix = "LiftArena.";
    private const string ContractsSuffix = ".Contracts";

    private static readonly Lazy<Architecture> LazyArchitecture = new(Load);

    public static Architecture Architecture => LazyArchitecture.Value;

    /// <summary>Module names ("Tenancy", "Billing", ...) that have an implementation assembly.</summary>
    public static IReadOnlyList<string> Modules =>
        Architecture.Assemblies
            .Select(a => Classify(a.Name))
            .Where(c => c.Kind == AssemblyKind.ModuleImplementation)
            .Select(c => c.Module!)
            .Distinct()
            .Order()
            .ToList();

    public static TheoryData<string> ModuleData => new(Modules);

    /// <summary>"LiftArena.Billing.Contracts, Version=..." → (ModuleContracts, "Billing").</summary>
    public static (AssemblyKind Kind, string? Module) Classify(string assemblyName)
    {
        var name = assemblyName.Split(',')[0].Trim();

        if (!name.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return (AssemblyKind.External, null);
        }

        return name switch
        {
            "LiftArena.Host" => (AssemblyKind.Host, null),
            "LiftArena.SharedKernel" => (AssemblyKind.SharedKernel, null),
            "LiftArena.ArchitectureTests" => (AssemblyKind.External, null),
            _ when name.EndsWith(".UnitTests", StringComparison.Ordinal) => (AssemblyKind.External, null),
            _ when name.EndsWith(ContractsSuffix, StringComparison.Ordinal) =>
                (AssemblyKind.ModuleContracts, name[Prefix.Length..^ContractsSuffix.Length]),
            _ => (AssemblyKind.ModuleImplementation, name[Prefix.Length..]),
        };
    }

    public static (AssemblyKind Kind, string? Module) Classify(IType type) => Classify(type.Assembly.Name);

    /// <summary>Types written by people (no compiler-generated closures, state machines or anonymous types).</summary>
    public static IEnumerable<IType> TypesOf(AssemblyKind kind, string? module = null) =>
        Architecture.Types.Where(t =>
        {
            var c = Classify(t);
            return c.Kind == kind && (module is null || c.Module == module) && !t.IsCompilerGenerated && !t.Name.StartsWith('<')
                && !IsInjectedByTooling(t);
        });

    /// <summary>A type's dependencies, without types injected by tooling.</summary>
    public static IEnumerable<(IType From, IType To)> DependenciesOf(IType type) =>
        type.Dependencies.Select(d => (From: type, To: d.Target)).Where(d => !IsInjectedByTooling(d.To));

    /// <summary>
    /// On Linux, code coverage rewrites the compiled assemblies and injects tracker classes into them (static
    /// instrumentation), so in CI our types seem to depend on a type inside our own assembly. Not part of our code.
    /// </summary>
    private static bool IsInjectedByTooling(IType type) =>
        type.Namespace.FullName.StartsWith("Microsoft.CodeCoverage", StringComparison.Ordinal);

    /// <summary>"Type → Dependency" lines for a failure message.</summary>
    public static string Describe(IEnumerable<(IType From, IType To)> violations) =>
        string.Join(Environment.NewLine, violations.Select(v => $"  {v.From.FullName} → {v.To.FullName}").Distinct());

    /// <summary>
    /// Starts at the Host (the composition root, which wires up every module) and follows assembly references.
    /// Only assemblies that are really used are loaded, so a stale .dll left in bin/ can't affect the result.
    /// </summary>
    private static Architecture Load()
    {
        var found = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var queue = new Queue<Assembly>([typeof(Program).Assembly]);

        while (queue.TryDequeue(out var assembly))
        {
            var name = assembly.GetName().Name!;
            if (Classify(name).Kind == AssemblyKind.External || !found.TryAdd(name, assembly))
            {
                continue;
            }

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (Classify(reference.Name!).Kind != AssemblyKind.External)
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
            }
        }

        return new ArchLoader().LoadAssemblies([.. found.Values]).Build();
    }
}
