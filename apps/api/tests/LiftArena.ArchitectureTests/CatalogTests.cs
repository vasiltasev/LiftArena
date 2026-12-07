namespace LiftArena.ArchitectureTests;

/// <summary>Guards against the other tests passing because they found nothing to check.</summary>
public class CatalogTests
{
    [Fact]
    public void Finds_the_known_modules_and_building_blocks()
    {
        ModuleCatalog.Modules.ShouldContain("Tenancy");
        ModuleCatalog.TypesOf(AssemblyKind.ModuleContracts, "Tenancy").ShouldNotBeEmpty();
        ModuleCatalog.TypesOf(AssemblyKind.SharedKernel).ShouldNotBeEmpty();
        ModuleCatalog.TypesOf(AssemblyKind.Host).ShouldNotBeEmpty();
    }
}
