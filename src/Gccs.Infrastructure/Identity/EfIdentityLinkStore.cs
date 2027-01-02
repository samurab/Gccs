using Gccs.Application.Audit;
using Gccs.Application.Identity;
using Gccs.Domain.Audit;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gccs.Infrastructure.Identity;

public sealed class EfIdentityLinkStore(GccsDbContext db, IAuditEventWriter audit) : IIdentityLinkStore
{
    private sealed record Row(Guid CaseId, Guid TenantId, Guid WorkforceDirectoryId, Guid OwnerId,
        Guid CustomerDirectoryId, Guid CustomerId, Guid ReviewerId, Guid MembershipId, int Step, DateTimeOffset OccurredAt,
        string? EmailBinding);

    public async Task LockAsync(CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Recovery requires a transaction.");
        // Serialize these rare decisions across instances, without blocking ordinary reads.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(183665112, 2)", ct);
    }

    public async Task<bool> TryLockEmailChangeAsync(CancellationToken ct)
    {
        // Prevent a new conflicting address, membership or invitation between the last
        // eligibility check and commit. Never queue behind unrelated tenant writes.
        var tx = db.Database.CurrentTransaction ?? throw new InvalidOperationException("A transaction is required.");
        const string point = "email_eligibility";
        await tx.CreateSavepointAsync(point, ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                LOCK TABLE gccs.tenants, gccs.users, gccs.tenant_memberships, gccs.tenant_invitations
                    IN SHARE ROW EXCLUSIVE MODE NOWAIT
                """, ct);
            await tx.ReleaseSavepointAsync(point, ct);
            return true;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            await tx.RollbackToSavepointAsync(point, ct);
            return false;
        }
    }

    public async Task<IReadOnlyList<LinkEvent>> HistoryAsync(IdentityLinkPlan plan, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<Row>($"""
            SELECT case_id AS "CaseId", tenant_id AS "TenantId", workforce_directory_id AS "WorkforceDirectoryId",
                   owner_id AS "OwnerId", customer_directory_id AS "CustomerDirectoryId", customer_id AS "CustomerId",
                   reviewer_id AS "ReviewerId", membership_id AS "MembershipId", step AS "Step", occurred_at AS "OccurredAt",
                   email_change_binding AS "EmailBinding"
            FROM gccs.identity_link_events WHERE case_id = {plan.CaseId} ORDER BY step
            """).ToListAsync(ct);
        return rows.Select(r => new LinkEvent(new(r.CaseId, r.TenantId, r.WorkforceDirectoryId, r.OwnerId,
            r.CustomerDirectoryId, r.CustomerId, r.ReviewerId)
            { OriginalEmail = plan.OriginalEmail, ReplacementEmail = plan.ReplacementEmail },
            r.MembershipId, (LinkStep)r.Step, r.OccurredAt, r.EmailBinding)).ToArray();
    }

    public async Task<Guid?> EligibleMembershipAsync(IdentityLinkPlan plan, string? email, CancellationToken ct,
        bool resolving = false)
    {
        if (!plan.Valid) return null;
        // A second membership would broaden the recovered identity's workspace list.
        var member = await db.TenantMemberships.AsNoTracking()
            .Where(m => m.UserId == plan.OwnerId && m.TenantId == plan.TenantId &&
                m.RoleName == RoleCatalog.Owner && m.Status == MembershipStatus.Active &&
                m.User!.Status == UserStatus.Active && m.User.TenantId == plan.TenantId &&
                m.Tenant!.Status == TenantStatus.Active && m.Tenant.DataPosture == TenantDataPosture.NoCui &&
                !db.TenantMemberships.Any(other => other.UserId == m.UserId && other.Id != m.Id) &&
                !db.Users.Any(u => u.Id == plan.CustomerId))
            .Select(m => new { m.Id, m.User!.Email }).SingleOrDefaultAsync(ct);
        if (member is null || (email != null && !string.Equals(email,
                plan.ReplacementEmail ?? member.Email, StringComparison.OrdinalIgnoreCase)))
            return null;

        if (plan.ReplacementEmail is { } target)
        {
            var expected = resolving ? target : plan.OriginalEmail;
            if (!string.Equals(member.Email, expected, StringComparison.OrdinalIgnoreCase)) return null;
            if (!resolving && (
                await db.Users.AnyAsync(u => u.Id != plan.OwnerId && u.Email.Trim().ToLower() == target, ct)
                || await db.TenantInvitations.AnyAsync(i => i.Status == TenantInvitationStatus.Pending &&
                    i.Email.Trim().ToLower() == target, ct))) return null;
        }

        // Prevent overlapping approvals even during a rolling configuration change.
        var unavailable = await db.Database.SqlQuery<bool>($"""
            SELECT NOT EXISTS (
              SELECT FROM pg_catalog.pg_trigger t
              WHERE t.tgrelid = 'gccs.identity_link_events'::regclass AND t.tgname = 'preserve_identity_link_history'
                AND t.tgfoid = to_regprocedure('gccs.preserve_identity_link_history()')
                AND t.tgenabled IN ('O','A') AND t.tgtype = 58 AND t.tgqual IS NULL AND t.tgattr = ''::int2vector
            ) OR EXISTS (
              SELECT 1 FROM gccs.identity_link_events a
              WHERE a.case_id <> {plan.CaseId} AND a.step = 3
                AND (a.owner_id IN ({plan.OwnerId}, {plan.CustomerId}) OR a.customer_id IN ({plan.OwnerId}, {plan.CustomerId}))
                AND NOT EXISTS (SELECT 1 FROM gccs.identity_link_events r WHERE r.case_id = a.case_id AND r.step = 4)
            ) AS "Value"
            """).SingleAsync(ct);
        return unavailable ? null : member.Id;
    }

    public async Task AppendAsync(LinkEvent entry, Guid actorId, CancellationToken ct)
    {
        var p = entry.Plan;
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Recovery requires a transaction.");
        if (entry.Step == LinkStep.Approved && p.ReplacementEmail is { } target)
        {
            var changed = await db.Users
                .Where(u => u.Id == p.OwnerId && u.TenantId == p.TenantId && u.Email.ToLower() == p.OriginalEmail)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.Email, target)
                    .SetProperty(u => u.UpdatedAt, entry.At).SetProperty(u => u.UpdatedByUserId, actorId), ct);
            if (changed != 1) throw new InvalidOperationException("Owner migration eligibility changed.");
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO gccs.identity_link_events
              (case_id, tenant_id, membership_id, workforce_directory_id, owner_id, customer_directory_id,
               customer_id, reviewer_id, step, actor_id, occurred_at, email_change_binding)
            VALUES ({p.CaseId}, {p.TenantId}, {entry.MembershipId}, {p.WorkforceDirectoryId}, {p.OwnerId},
                    {p.CustomerDirectoryId}, {p.CustomerId}, {p.ReviewerId}, {(int)entry.Step}, {actorId}, {entry.At}, {entry.EmailBinding})
            """, ct);
        var action = entry.Step switch
        {
            LinkStep.Approved => AuditAction.Approved,
            LinkStep.Revoked => AuditAction.PermissionChanged,
            _ => AuditAction.Created
        };
        var migration = p.ReplacementEmail != null;
        var summary = migration ? $"Owner email migration {entry.Step}." : $"Customer identity link {entry.Step}.";
        await audit.WriteAsync(p.TenantId, actorId, action, "IdentityLink", p.CaseId.ToString(),
            summary, new Dictionary<string, string>
            {
                ["eventType"] = migration ? $"owner-email-migration-{entry.Step}" : $"IdentityLink{entry.Step}",
                ["identityPlane"] = entry.Step == LinkStep.Confirmed ? "customer" : "workforce"
            }, ct);
    }
}
