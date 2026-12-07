using System.Xml.Linq;

namespace LiftArena.ArchitectureTests;

/// <summary>
/// Checks the module .csproj files themselves. The type rules only see references the code uses; this also catches
/// a reference that was added but not used yet, before anyone builds on it.
/// </summary>
public class ProjectReferenceTests
{
    public static TheoryData<string> ModuleProjects => new(
        Directory.EnumerateFiles(Path.Combine(ApiRoot, "src", "Modules"), "*.csproj", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(ApiRoot, path).Replace('\\', '/'))
            .Order());

    [Fact]
    public void Module_projects_are_found()
    {
        ModuleProjects.Count.ShouldBeGreaterThan(0);
    }

    [Theory]
    [MemberData(nameof(ModuleProjects))]
    public void Module_project_references_only_SharedKernel_and_Contracts(string project)
    {
        var forbidden = ProjectReferences(project)
            .Where(name => name != "LiftArena.SharedKernel" && !name.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToList();

        forbidden.ShouldBeEmpty($"{project} may reference only LiftArena.SharedKernel and *.Contracts projects, not: {string.Join(", ", forbidden)}");
    }

    [Theory]
    [MemberData(nameof(ModuleProjects))]
    public void Contracts_project_has_no_EF_Core_or_ASP_NET_Core_reference(string project)
    {
        if (!Path.GetFileNameWithoutExtension(project).EndsWith(".Contracts", StringComparison.Ordinal))
        {
            return;
        }

        var doc = XDocument.Load(Path.Combine(ApiRoot, project));
        var heavy = doc.Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "FrameworkReference")
            .Select(e => (string?)e.Attribute("Include") ?? "")
            .Where(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                        || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
            .ToList();

        heavy.ShouldBeEmpty($"{project} must stay lightweight (no EF Core or ASP.NET Core), found: {string.Join(", ", heavy)}");
    }

    private static IEnumerable<string> ProjectReferences(string project) =>
        XDocument.Load(Path.Combine(ApiRoot, project))
            .Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(((string?)e.Attribute("Include") ?? "").Replace('\\', '/')));

    /// <summary>apps/api, found by walking up from the test output folder to LiftArena.slnx.</summary>
    private static string ApiRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LiftArena.slnx")))
            {
                dir = dir.Parent;
            }

            return dir?.FullName ?? throw new InvalidOperationException("LiftArena.slnx not found above the test output.");
        }
    }
}
