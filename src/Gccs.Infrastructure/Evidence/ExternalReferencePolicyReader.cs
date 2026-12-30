using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Gccs.Application.Evidence;
using Gccs.Application.NoCui;
using Gccs.Domain.Evidence;
using Gccs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Gccs.Infrastructure.Evidence;

public sealed class ExternalReferencePolicyReader(GccsDbContext database, TimeProvider clock) : IExternalReferencePolicy
{
    private sealed record Snapshot(long Sequence, string Payload);
    private sealed record Settings(Guid TenantId, Guid ContractClauseId, string ObligationId, bool Enabled,
        string Mode, int Revision, DateTimeOffset ExpiresAt, string ApprovalId, string NoticeVersion,
        bool ManualTransferApproved, string? ProcedureId = null, string? Origin = null, string? Page = null,
        string? ApprovedHost = null, string? ApprovedPage = null, EvidenceRequirement[]? Requirements = null);

    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    // Acquire before the first statement establishes the serializable snapshot.
    public Task LockAsync(CancellationToken ct) =>
        database.Database.ExecuteSqlRawAsync("LOCK TABLE gccs.external_reference_policies IN SHARE MODE", ct);

    public Task<ExternalReferencePolicy?> CurrentAsync(Guid tenantId, Guid contractClauseId, string obligationId, CancellationToken ct) =>
        ResolveAsync(tenantId, contractClauseId, obligationId, false, ct);

    // Only the admin service may inspect an expired scope. All other authorization checks still apply.
    internal async Task<ExternalReferencePolicy?> ResolveAsync(Guid tenantId, Guid contractClauseId,
        string obligationId, bool includeExpired, CancellationToken ct)
    {
        // EF creates the storage first. No access between schema creation and the
        // independently checked SQL installation, or if any required trigger is disabled.
        if (!await database.Database.SqlQuery<bool>($"""
            SELECT to_regprocedure('gccs.external_reference_protections_ready()') IS NOT NULL AS "Value"
            """).SingleAsync(ct) ||
            !await database.Database.SqlQuery<bool>($"""
            SELECT gccs.external_reference_protections_ready() AND EXISTS (
                SELECT FROM pg_catalog.pg_trigger
                WHERE tgrelid = 'gccs.external_references'::regclass
                    AND tgname = 'guard_reference_requirements'
                    AND tgfoid = to_regprocedure('gccs.guard_reference_requirements()')
                    AND tgenabled IN ('O','A') AND NOT tgisinternal
            ) AS "Value"
            """).SingleAsync(ct)) return null;

        var global = await database.Database.SqlQuery<Snapshot>($"""
            SELECT sequence AS "Sequence", payload AS "Payload" FROM gccs.external_reference_policies
            WHERE tenant_id IS NULL ORDER BY sequence DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);
        if (global?.Payload != "Enabled") return null;
        var current = await database.Database.SqlQuery<Snapshot>($"""
            SELECT sequence AS "Sequence", payload AS "Payload" FROM gccs.external_reference_policies
            WHERE tenant_id = {tenantId} ORDER BY sequence DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);
        if (current == null || current.Sequence <= global.Sequence) return null;
        var ordinal = await database.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM gccs.external_reference_policies
            WHERE tenant_id = {tenantId}
            """).SingleAsync(ct);
        var policy = Parse(current.Payload, tenantId, contractClauseId, obligationId, ordinal, current.Sequence, includeExpired ? DateTimeOffset.MinValue : clock.GetUtcNow(), includeExpired);
        if (policy == null) return null;
        // A fresh revision cannot reuse an approval from a previous activation.
        var approval = Approval(current.Payload);
        var prior = database.Database.SqlQuery<string>($"""
            SELECT payload AS "Value" FROM gccs.external_reference_policies
            WHERE tenant_id = {tenantId} AND sequence < {current.Sequence}
            """);
        await foreach (var payload in prior.AsAsyncEnumerable().WithCancellation(ct))
            if (Approval(payload) == approval) return null;
        return policy;
    }

    private static string? Approval(string payload)
    {
        if (payload.Length > 4096) return null;
        try { return JsonSerializer.Deserialize<Settings>(payload, Strict)?.ApprovalId; }
        catch (JsonException) { return null; }
    }

    public static ExternalReferencePolicy? Parse(string payload, Guid tenantId, Guid clause, string obligation,
        int requiredRevision, long sequence, DateTimeOffset now, bool administrative = false)
    {
        if (payload.Length > 4096 || payload.Contains('\\')) return null;
        try
        {
            var settings = JsonSerializer.Deserialize<Settings>(payload, Strict);
            if (settings is not { ManualTransferApproved: true } ||
                (settings.Mode == "PortalSetup" ? settings.Enabled || !administrative : !settings.Enabled) ||
                settings.TenantId != tenantId || settings.ContractClauseId != clause || settings.ObligationId != obligation ||
                settings.Revision <= 0 || settings.Revision != requiredRevision || settings.ExpiresAt.Offset != TimeSpan.Zero ||
                settings.ExpiresAt <= now || settings.NoticeVersion != NoCuiNotice.CurrentVersion ||
                !EvidenceRequirement.ValidPolicy(settings.Requirements) || !Identifier(settings.ApprovalId)) return null;
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Null) ||
                !document.RootElement.GetProperty("expiresAt").GetString()!.EndsWith('Z')) return null;
            string? target = null;
            switch (settings.Mode)
            {
                case "ManualLookup" when Identifier(settings.ProcedureId) && settings.Origin == null &&
                    settings.Page == null && settings.ApprovedHost == null && settings.ApprovedPage == null:
                    break;
                case "PortalSetup" when settings.ProcedureId == null && settings.Origin == null && settings.Page == null &&
                    settings.ApprovedPage == null && settings.ApprovedHost is { } reserved && ValidHost(reserved):
                    break;
                case "ApprovedPortal" when settings.ProcedureId == null && settings.ApprovedHost is { } host &&
                    settings.Page is { } page && settings.Origin == "https://" + host && page == settings.ApprovedPage:
                    target = settings.Origin + page;
                    if (!ValidDestination(host, target)) return null;
                    break;
                default: return null;
            }
            var binding = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{sequence}:{payload}"))));
            return new(settings.Mode, settings.Revision, binding, target, settings.ExpiresAt, settings.Requirements, settings.ApprovedHost);
        }
        catch (JsonException) { return null; }
    }

    private static bool ValidHost(string host) =>
        !host.StartsWith("xn--", StringComparison.Ordinal) &&
        Regex.IsMatch(host, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.sharepoint\.us\z");

    internal static bool ValidDestination(string host, string target)
    {
        var origin = "https://" + host;
        if (!ValidHost(host) || target.Length > 256 || !target.StartsWith(origin, StringComparison.Ordinal)) return false;
        var page = target[origin.Length..];
        return Regex.IsMatch(page, @"\A/sites/[A-Za-z0-9][A-Za-z0-9_-]{0,63}/SitePages/[A-Za-z0-9][A-Za-z0-9_-]{0,63}\.aspx\z") &&
            Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.AbsoluteUri == target &&
            uri.Host == host && uri.AbsolutePath == page;
    }

    private static bool Identifier(string? value) =>
        value != null && Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z");
}
