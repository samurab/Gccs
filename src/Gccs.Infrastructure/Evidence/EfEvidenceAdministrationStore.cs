using System.Text.Json;
using Gccs.Application.Evidence;
using Gccs.Application.Security;
using Gccs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gccs.Infrastructure.Evidence;

public sealed class EfEvidenceAdministrationStore(GccsDbContext db, ICurrentTenantContext tenant,
    TimeProvider clock) : IEvidenceAdministrationStore
{
    private sealed record Source(long Sequence, int Revision, string Payload);

    public async Task LockForChangeAsync(CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "LOCK TABLE gccs.external_reference_policies IN SHARE ROW EXCLUSIVE MODE NOWAIT", ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            throw new ExternalReferenceException(409);
        }
    }

    public async Task<AdministrationSource> ReadAsync(CancellationToken ct)
    {
        var ready = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT FROM pg_catalog.pg_trigger t
                WHERE t.tgrelid=to_regclass('gccs.evidence_policy_actions')
                  AND t.tgname='preserve_evidence_policy_actions' AND t.tgenabled IN ('O','A')
                  AND t.tgtype=58 AND t.tgqual IS NULL AND t.tgattr=''::int2vector
                  AND t.tgfoid=to_regprocedure('gccs.protect_external_reference_history()')
                  AND EXISTS (SELECT FROM pg_catalog.pg_trigger w
                    WHERE w.tgrelid=to_regclass('gccs.evidence_policy_withdrawals')
                      AND w.tgname='preserve_evidence_policy_withdrawals' AND w.tgenabled IN ('O','A')
                      AND w.tgtype=58 AND w.tgqual IS NULL AND w.tgattr=''::int2vector AND w.tgfoid=t.tgfoid)
                  AND has_function_privilege(
                    to_regprocedure('gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid)'), 'EXECUTE')
            ) AS "Value"
            """).SingleAsync(ct);
        if (!ready) throw new ExternalReferenceException(404);
        var row = await db.Database.SqlQuery<Source>($"""
            SELECT sequence AS "Sequence", (count(*) OVER ())::int AS "Revision", payload AS "Payload"
            FROM gccs.external_reference_policies WHERE tenant_id={tenant.TenantId}
            ORDER BY sequence DESC LIMIT 1
            """).SingleOrDefaultAsync(ct) ?? throw new ExternalReferenceException(404);
        var history = await db.Database.SqlQuery<PolicyEvent>($"""
            SELECT COALESCE(u.display_name, 'Former member') AS "ActorName", e.action AS "Action",
                e.occurred_at AS "OccurredAt", e.expires_at AS "ExpiresAt"
            FROM gccs.evidence_policy_actions a
            LEFT JOIN gccs.tenant_memberships m ON m.tenant_id=a.tenant_id AND m.id=a.membership_id AND m.user_id=a.actor_id
            LEFT JOIN gccs.users u ON u.id=m.user_id
            CROSS JOIN LATERAL (
                SELECT a.action, a.occurred_at, a.expires_at
                UNION ALL
                SELECT 'Withdrawn', w.occurred_at, NULL::timestamptz
                FROM gccs.evidence_policy_withdrawals w WHERE w.request_id=a.id
            ) e
            WHERE a.tenant_id={tenant.TenantId}
            ORDER BY e.occurred_at DESC LIMIT 20
            """).ToArrayAsync(ct);
        if (row.Payload == "Disabled")
            return new(row.Sequence, row.Revision, Guid.Empty, "", null, null, history);
        if (row.Payload.Length > 4096) throw new ExternalReferenceException(404);
        using var document = Parse(row.Payload);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("contractClauseId", out var key) ||
            key.ValueKind != JsonValueKind.String || !key.TryGetGuid(out var clause) ||
            !root.TryGetProperty("obligationId", out var parent) || parent.ValueKind != JsonValueKind.String)
            throw new ExternalReferenceException(404);
        var obligation = parent.GetString()!;
        var policy = await new ExternalReferencePolicyReader(db, clock)
            .ResolveAsync(tenant.TenantId, clause, obligation, true, ct) ?? throw new ExternalReferenceException(404);
        var request = await db.Database.SqlQuery<PolicyRequest>($"""
            SELECT id AS "Id", actor_id AS "Actor", membership_id AS "Membership",
                occurred_at AS "RequestedAt", expires_at AS "ProposedExpiry"
            FROM gccs.evidence_policy_actions
            WHERE tenant_id={tenant.TenantId} AND policy_sequence={row.Sequence} AND action='Requested'
              AND NOT EXISTS (SELECT FROM gccs.evidence_policy_withdrawals w WHERE w.request_id=evidence_policy_actions.id)
            ORDER BY occurred_at DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);
        return new(row.Sequence, row.Revision, clause, obligation, policy, request, history);
    }

    private static JsonDocument Parse(string payload)
    {
        try { return JsonDocument.Parse(payload); }
        catch (JsonException) { throw new ExternalReferenceException(404); }
    }

    public async Task ApplyAsync(long source, string action, Guid? requestId, CancellationToken ct)
    {
        try
        {
            var applied = await db.Database.SqlQuery<bool>($"""
                SELECT gccs.apply_evidence_policy_action({tenant.TenantId},{tenant.UserId},{source},
                    {action},CAST({requestId} AS uuid)) AS "Value"
                """).SingleAsync(ct);
            if (!applied) throw new ExternalReferenceException(409);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.LockNotAvailable or
            PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.DeadlockDetected)
        {
            throw new ExternalReferenceException(409);
        }
    }
}
