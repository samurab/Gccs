using Gccs.Application.Common;
using Gccs.Application.Evidence;
using Gccs.Application.NoCui;
using Gccs.Application.Notifications;
using Gccs.Application.Security;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure.Evidence;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Gccs.Infrastructure.Notifications;

public sealed class EfEvidenceRenewalNotifications(GccsDbContext db, TimeProvider clock,
    DataHandlingNoticePackage package, DataHandlingNoticeService notices, IApplicationTransaction transaction,
    IAssignmentEmailSender sender, AssignmentEmailDeliverySettings settings, PortalConfigurationEnabled? portal = null)
    : IEvidenceRenewalNotifications, IEvidenceRenewalProcessor
{
    private sealed record Scope(Guid TenantId) : ICurrentTenantContext
    {
        public Guid UserId => Guid.Empty;
        public string UserEmail => "";
        public bool IsBackgroundOperation => true;
    }

    private sealed record Recipient(Guid User, Guid Membership, string Email, bool EmailEnabled);
    private sealed record Snapshot(AdministrationSource Source, Recipient[] Members, DateTimeOffset Now)
    {
        public RenewalAlert? Due(Recipient member)
        {
            var alert = RenewalAlert.Due(Source, Now, member.User, member.Membership,
                Source.Request is { } request && Members.Any(m => m.Membership == request.Membership && m.User == request.Actor));

            // Evaluate eligibility at full precision. Only the notice deadline must match
            // the microseconds persisted by PostgreSQL when rechecking delivery and inbox visibility.
            if (alert?.Deadline is not { } deadline) return alert;
            var remainder = deadline.Ticks % TimeSpan.TicksPerMicrosecond;
            return remainder == 0 ? alert : alert with { Deadline = deadline.AddTicks(-remainder) };
        }

        public bool Current(EvidenceNotice item, Recipient member)
        {
            if (item.ClosedAt != null || item.PolicySequence != Source.Sequence || item.MembershipId != member.Membership)
                return false;
            var kind = Enum.Parse<RenewalNoticeKind>(item.Kind);
            if (RenewalAlert.NeedsDecision(kind) || kind == RenewalNoticeKind.Expiring)
                return Due(member) == Alert(item);
            return item.CreatedAt.AddHours(24) > Now;
        }
    }

    private static RenewalAlert Alert(EvidenceNotice item) =>
        new(item.EventId, Enum.Parse<RenewalNoticeKind>(item.Kind), item.Deadline);

    private async Task<Snapshot?> LoadAsync(Guid tenantId, CancellationToken ct)
    {
        var scope = new Scope(tenantId);
        var references = new EfExternalReferenceRepository(db, scope);
        var members = (await references.MembersAsync(ct)).Where(m =>
            m.RoleName is RoleCatalog.Admin or RoleCatalog.Owner &&
            RoleCatalog.GetPermissions(m.RoleName).IsSupersetOf(
                [Permission.ManageUsers, Permission.ViewContracts, Permission.ViewEvidence, Permission.ViewObligations]))
            .Select(m => m.MembershipId).ToArray();
        if (members.Length == 0) return null;
        if (!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM gccs.external_reference_policies
                WHERE tenant_id={tenantId} AND sequence > (SELECT sequence FROM gccs.external_reference_policies
                    WHERE tenant_id IS NULL ORDER BY sequence DESC LIMIT 1))
                AND (SELECT payload='Enabled' FROM gccs.external_reference_policies
                    WHERE tenant_id IS NULL ORDER BY sequence DESC LIMIT 1) AS "Value"
            """).SingleAsync(ct)) return null;
        AdministrationSource source;
        try { source = await new EfEvidenceAdministrationStore(db, scope, clock, portal).ReadAsync(ct); }
        catch (ExternalReferenceException e) when (e.StatusCode == 404) { return null; }
        if (source.Policy != null && await references.FindContractAsync(source.Clause, source.Obligation, ct) == null)
            return null;
        var notice = await notices.GetPublishedAsync(package.Root, TenantDataPosture.NoCui, "EvidenceUpload", ct);
        if (notice == null) return null;
        var recipients = await db.TenantMemberships.AsNoTracking().Where(m => m.TenantId == tenantId &&
            members.Contains(m.Id) && m.Status == MembershipStatus.Active && m.User!.Status == UserStatus.Active &&
            (m.RoleName == RoleCatalog.Owner || m.RoleName == RoleCatalog.Admin) &&
            db.NoCuiAcknowledgements.Any(a => a.TenantId == tenantId && a.UserId == m.UserId &&
                a.NoticeVersion == NoCuiNotice.CurrentVersion) &&
            db.DataHandlingNoticeAcknowledgements.Any(a => a.TenantId == tenantId && a.UserId == m.UserId &&
                a.Mode == TenantDataPosture.NoCui && a.WorkflowContext == "EvidenceUpload" &&
                a.NoticeId == notice.NoticeId && a.NoticeVersion == notice.Version))
            .Select(m => new Recipient(m.UserId, m.Id, m.User!.Email,
                !db.NotificationPreferences.Any(p => p.TenantId == tenantId && p.UserId == m.UserId &&
                    !p.EvidenceRequestNotificationsEnabled))).ToArrayAsync(ct);
        return new(source, recipients, clock.GetUtcNow());
    }

    public Task<Guid[]> TenantsAsync(CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT tenant_id AS "Value" FROM gccs.external_reference_policies WHERE tenant_id IS NOT NULL
            """).ToArrayAsync(ct);

    public Task ChangedAsync(Guid tenantId, string action, PolicyRequest? previous, CancellationToken ct) =>
        ReconcileAsync(tenantId, action, previous, ct);

    private async Task ReconcileAsync(Guid tenantId, string? action, PolicyRequest? previous, CancellationToken ct)
    {
        var snapshot = await LoadAsync(tenantId, ct);
        if (snapshot == null) return;
        var now = snapshot.Now;
        var sequence = snapshot.Source.Sequence;
        var items = await db.Set<EvidenceNotice>().Where(n => n.TenantId == tenantId &&
            (n.ClosedAt == null || n.PolicySequence == sequence)).ToListAsync(ct);
        foreach (var item in items.Where(n => n.ClosedAt == null))
        {
            if (snapshot.Members.Any(m => snapshot.Current(item, m))) continue;
            item.ClosedAt = now;
            if (item.EmailState == "Queued") item.EmailState = "Cancelled";
            Audit(item, "Closed");
        }
        foreach (var recipient in snapshot.Members)
        {
            // A replacement can arrive after expiry but before the next worker pass.
            if (action == "Requested" && previous is { PortalUrl: null } && previous.RequestedAt.AddHours(24) <= now &&
                previous.RequestedAt.AddHours(48) > now && previous.Membership == recipient.Membership &&
                previous.Actor == recipient.User)
                Add(new(previous.Id, RenewalNoticeKind.TimedOut, null), recipient);
            var change = RenewalAlert.Transition(action, previous, recipient.User, recipient.Membership);
            if (change != null) Add(change, recipient);
            var due = snapshot.Due(recipient);
            if (due != null && (action == null || RenewalAlert.NeedsDecision(due.Kind))) Add(due, recipient);
        }
        await db.SaveChangesAsync(ct);

        void Add(RenewalAlert alert, Recipient recipient)
        {
            var kind = alert.Kind.ToString();
            if (items.Any(n => n.PolicySequence == sequence && n.EventId == alert.EventId &&
                n.Kind == kind && n.MembershipId == recipient.Membership)) return;
            var row = new EvidenceNotice
            {
                Id = Guid.NewGuid(), TenantId = tenantId, MembershipId = recipient.Membership,
                PolicySequence = sequence, EventId = alert.EventId, Kind = kind, Deadline = alert.Deadline,
                CreatedAt = now, EmailState = recipient.EmailEnabled && sender.IsConfigured ? "Queued" : "Suppressed"
            };
            db.Add(row);
            Audit(row, row.EmailState);
        }
    }

    public async Task<IReadOnlyList<NotificationCenterItemDto>> InboxAsync(Guid tenantId, Guid userId, Guid? markRead, CancellationToken ct)
    {
        var inbox = db.Set<EvidenceNotice>().AsNoTracking().Where(n => n.TenantId == tenantId && n.ClosedAt == null &&
            (markRead == null || n.Id == markRead) && db.TenantMemberships.Any(m => m.TenantId == tenantId &&
                m.UserId == userId && m.Id == n.MembershipId));
        var rows = await inbox.ToArrayAsync(ct);
        if (rows.Length == 0) return [];
        var snapshot = await LoadAsync(tenantId, ct);
        if (snapshot == null || snapshot.Members.SingleOrDefault(m => m.User == userId) is not { } member) return [];
        var result = new List<NotificationCenterItemDto>();
        foreach (var item in rows.Where(n => snapshot.Current(n, member)))
        {
            if (markRead != null && item.ReadAt == null)
            {
                // Only the transaction that changes unread to read may append the audit.
                // Concurrent retries return the winner's persisted timestamp.
                item.ReadAt = await transaction.ExecuteAsync(async token =>
                {
                    var target = inbox.Where(n => n.Id == item.Id && n.MembershipId == member.Membership &&
                        n.PolicySequence == snapshot.Source.Sequence);
                    var changed = await target.Where(n => n.ReadAt == null)
                        .ExecuteUpdateAsync(update => update.SetProperty(n => n.ReadAt, snapshot.Now), token);
                    if (changed == 1)
                    {
                        Audit(item, "Read", userId);
                        await db.SaveChangesAsync(token);
                    }
                    return await target.Select(n => n.ReadAt).SingleOrDefaultAsync(token);
                }, ct);
                if (item.ReadAt == null) continue;
            }
            var alert = Alert(item);
            result.Add(new(item.Id, tenantId, userId, item.Id, "Evidence administration", RenewalAlert.Settings,
                alert.Kind == RenewalNoticeKind.PortalApproval ? "portal_approval" :
                RenewalAlert.NeedsDecision(alert.Kind) ? "evidence_approval" : "evidence_renewal",
                "Delivered", alert.Text, item.CreatedAt, item.ReadAt));
        }
        return result;
    }

    private void Audit(EvidenceNotice item, string state, Guid? actor = null) =>
        db.AuditLogEntries.Add(new AuditLogEntryEntity
        {
            Id = Guid.NewGuid(), TenantId = item.TenantId, ActorUserId = actor, Action = AuditAction.Updated,
            EntityType = "EvidenceNotification", EntityId = item.Id.ToString(), OccurredAt = clock.GetUtcNow(),
            Summary = $"Evidence notification {item.Kind} · {state}", MetadataJson = "{}"
        });

    public async Task ProcessAsync(Guid tenantId, CancellationToken ct)
    {
        await transaction.ExecuteAsync(async token =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({tenantId.ToString()}, 401))", token);
            await new ExternalReferencePolicyReader(db, clock).LockAsync(token);
            await ReconcileAsync(tenantId, null, null, token);
            return true;
        }, ct);
        if (!sender.IsConfigured) return;
        var queue = await db.Set<EvidenceNotice>().Where(n => n.TenantId == tenantId && n.ClosedAt == null &&
            n.EmailState == "Queued").OrderBy(n => n.CreatedAt).Take(100).ToArrayAsync(ct);
        foreach (var item in queue)
        {
            // Commit an exclusive claim before contacting the provider. Never automatically replay ambiguous sends.
            var claimed = await transaction.ExecuteAsync(async token =>
            {
                var won = await db.Set<EvidenceNotice>().Where(n => n.Id == item.Id && n.TenantId == tenantId &&
                    n.EmailState == "Queued" && n.ClosedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(n => n.EmailState, "Claimed"), token);
                if (won == 1) { Audit(item, "Claimed"); await db.SaveChangesAsync(token); }
                return won == 1;
            }, ct);
            if (!claimed) continue;
            await db.Entry(item).ReloadAsync(ct);
            var snapshot = await LoadAsync(tenantId, ct);
            var member = snapshot?.Members.SingleOrDefault(m => m.Membership == item.MembershipId);
            var outcome = "Cancelled";
            if (snapshot != null && member is { EmailEnabled: true } && snapshot.Current(item, member) &&
                !string.IsNullOrWhiteSpace(member.Email) &&
                Uri.TryCreate(settings.PublicWebBaseUrl, UriKind.Absolute, out var origin) &&
                origin.Scheme == "https" && origin.UserInfo.Length == 0)
            {
                try
                {
                    await sender.SendAsync(new AssignmentEmailMessage(item.Id, member.Email, "",
                        new Uri(origin, RenewalAlert.Settings).AbsoluteUri) { Renewal = Alert(item) }, ct);
                    outcome = "Sent";
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { outcome = "Unconfirmed"; }
            }
            item.EmailState = outcome;
            Audit(item, outcome);
            await db.SaveChangesAsync(ct);
        }
    }
}
