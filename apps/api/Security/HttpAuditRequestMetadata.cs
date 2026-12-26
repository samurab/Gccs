using Gccs.Application.Audit;

namespace Gccs.Api.Security;

public sealed class HttpAuditRequestMetadata(IHttpContextAccessor httpContextAccessor) : IAuditRequestMetadata
{
    public string IpAddress
    {
        get
        {
            if (httpContextAccessor.HttpContext is not { } context) return string.Empty;
            var peer = context.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
            return ApiRequestDiagnostics.IsExternalReference(context)
                ? peer
                : context.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim() ?? peer;
        }
    }

    public string UserAgent =>
        httpContextAccessor.HttpContext is { } context && !ApiRequestDiagnostics.IsExternalReference(context)
            ? context.Request.Headers.UserAgent.ToString()
            : string.Empty;

    public string CorrelationId =>
        httpContextAccessor.HttpContext is { } httpContext
            ? ApiCorrelation.Get(httpContext)
            : string.Empty;
}
