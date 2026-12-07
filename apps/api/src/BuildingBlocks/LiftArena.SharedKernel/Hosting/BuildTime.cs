using System.Reflection;

namespace LiftArena.SharedKernel.Hosting;

public static class BuildTime
{
    /// <summary>
    /// True while the build generates the OpenAPI document. The generator starts the app (hosted services and startup
    /// validation included) without secrets or connection strings, so background work and "fail at boot" checks must be
    /// skipped then. Microsoft's documented check.
    /// </summary>
    public static bool IsGeneratingOpenApiDocument =>
        Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
