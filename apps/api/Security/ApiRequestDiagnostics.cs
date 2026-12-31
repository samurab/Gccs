namespace Gccs.Api.Security;

internal static class ApiRequestDiagnostics
{
    // Also recognize requests rejected before binding, including malformed IDs and unmatched actions.
    internal static bool IsExternalReference(HttpContext context)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api/external-references")) return true;
        if (!path.StartsWithSegments("/api/contract-obligations", out var rest)) return false;

        var segments = rest.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments is { Length: >= 3 } &&
            string.Equals(segments[2], "external-references", StringComparison.OrdinalIgnoreCase);
    }

    internal static string Path(HttpContext context) =>
        IsExternalReference(context)
            ? (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "/api/external-references"
            : context.Request.Path.Value ?? string.Empty;
}
