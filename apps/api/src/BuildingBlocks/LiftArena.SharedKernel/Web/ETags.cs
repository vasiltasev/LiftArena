using LiftArena.SharedKernel.Domain;
using Microsoft.AspNetCore.Http;

namespace LiftArena.SharedKernel.Web;

/// <summary>
/// Optimistic concurrency for forms (docs/api-design.md: ETag / If-Match on editable config). GET sends the row's
/// version (Postgres xmin, <c>IVersioned</c>) as the ETag; an edit must send it back in If-Match. If someone saved in
/// between, the versions differ and the edit is refused with 412 instead of silently overwriting their change.
/// </summary>
public static class ETags
{
    public static readonly Error Missing =
        new("common.precondition_required", "Send the If-Match header with the ETag from GET.", ErrorType.PreconditionRequired);

    public static readonly Error Stale =
        new("common.precondition_failed", "Someone else saved a change in the meantime; reload and try again.", ErrorType.PreconditionFailed);

    public static string Format(uint version) => $"\"{version}\"";

    public static void Set(HttpResponse response, uint version)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = Format(version);
    }

    /// <summary>Reads If-Match (strong or weak form). False when missing or not one of our ETags.</summary>
    public static bool TryReadIfMatch(HttpRequest request, out uint version)
    {
        ArgumentNullException.ThrowIfNull(request);
        var value = request.Headers.IfMatch.ToString().Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return uint.TryParse(value.Trim('"'), out version);
    }
}
