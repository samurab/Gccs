using Gccs.Application.Notifications;
using Gccs.Application.Audit;
using Gccs.Application.Common;
using Gccs.Application.NoCui;
using Gccs.Application.Security;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;
using Gccs.Domain.Identity;

namespace Gccs.Application.Evidence;

public sealed record PolicyEvent(string ActorName, string Action, DateTimeOffset OccurredAt, DateTimeOffset? ExpiresAt);
public sealed record Renewal(Guid Id, DateTimeOffset ProposedExpiry, DateTimeOffset DecisionDeadline, bool RequestedByMe, string RequesterName, bool CanWithdraw);
public sealed record AdministrationView(string Status, string? Mode, int Revision, string? Binding,
    DateTimeOffset? ExpiresAt, int ReconfirmationCount, Renewal? Pending, bool CanRequest,
    bool CanApprove, bool CanSuspend, PolicyEvent[] History);
public sealed record PolicyCommand(string Binding, Guid? RequestId = null);

// Internal only. Never serialize the underlying policy, scope keys or actors to the browser.
public sealed record AdministrationSource(long Sequence, int Revision, Guid Clause, string Obligation,
    ExternalReferencePolicy? Policy, PolicyRequest? Request, PolicyEvent[] History);
public sealed record PolicyRequest(Guid Id, Guid Actor, Guid Membership, DateTimeOffset RequestedAt, DateTimeOffset ProposedExpiry);
public interface IEvidenceAdministrationStore
{
    Task LockForChangeAsync(CancellationToken ct);
    Task<AdministrationSource> ReadAsync(CancellationToken ct);
    Task ApplyAsync(long source, string action, Guid? requestId, CancellationToken ct);
}

public sealed class EvidenceAdministration(ICurrentTenantContext tenant, IExternalReferenceRepository repository,
    IExternalReferencePolicy policies, IEvidenceAdministrationStore store,
    NoCuiAcknowledgementStatusService acknowledgement, ContentClassificationPolicy classification,
    IApplicationTransaction transaction, IAuditEventWriter audit, TimeProvider clock,
    IEvidenceRenewalNotifications? notifications = null)
{
    public Task<AdministrationView> ReadAsync(CancellationToken ct) =>
        transaction.ExecuteSerializableAsync(async token => (await LoadAsync(token)).View, ct);

    private static bool Admin(ExternalMember member) =>
        member.RoleName is RoleCatalog.Admin or RoleCatalog.Owner &&
        RoleCatalog.GetPermissions(member.RoleName).Contains(Permission.ManageUsers);

    private async Task<(AdministrationSource Source, AdministrationView View)> LoadAsync(CancellationToken ct)
    {
        await policies.LockAsync(ct);
        var members = await repository.MembersAsync(ct);
        var actor = members.SingleOrDefault(x => x.UserId == tenant.UserId);
        if (actor == null || !Admin(actor)) throw new ExternalReferenceException(403);
        var notice = await acknowledgement.GetCurrentStatusAsync(ct);
        if (!notice.IsAcknowledged || notice.TenantId != tenant.TenantId || notice.AcknowledgedByUserId != tenant.UserId ||
            notice.NoticeVersion != NoCuiNotice.CurrentVersion) throw new ExternalReferenceException(403);
        var source = await store.ReadAsync(ct);
        if (source.Policy is not { } policy)
            return (source, new("Suspended", null, source.Revision, null, null, 0, null, false, false, false, source.History));

        var contract = await repository.FindContractAsync(source.Clause, source.Obligation, ct)
            ?? throw new ExternalReferenceException(404);
        await classification.EnsureAllowedAsync(ContentClassificationPolicy.DefaultUnclassified(),
            TenantDataHandlingWorkflow.EvidenceUpload, tenant.UserId, "Contract", contract.ToString(), ct);
        var now = clock.GetUtcNow();
        var access = new ExternalReferenceService.Access(contract, actor, members, policy, now,
            await repository.InvalidatedAsync(source.Clause, source.Obligation, ct));
        var rows = await repository.ListAsync(source.Clause, source.Obligation, ct);
        var count = rows.Count(row => access.Lifecycle(row).State == "ReconfirmationRequired");
        Renewal? pending = null;
        var canApprove = false;
        var windowOpen = policy.RenewalWindowOpen(now);
        if (source.Request is { } req && req.RequestedAt.AddHours(24) > now)
        {
            var requester = members.SingleOrDefault(x => x.UserId == req.Actor && x.MembershipId == req.Membership);
            pending = new(req.Id, req.ProposedExpiry, req.RequestedAt.AddHours(24), req.Actor == tenant.UserId,
                requester?.DisplayName ?? "Former member", actor.MembershipId == req.Membership && actor.UserId == req.Actor);
            canApprove = windowOpen && !pending.RequestedByMe && requester != null && Admin(requester);
        }
        return (source, new(policy.ExpiresAt <= now ? "Expired" : "Active", policy.Mode, source.Revision,
            policy.Binding, policy.ExpiresAt, count, pending, windowOpen && pending == null, canApprove, true, source.History));
    }

    public Task ChangeAsync(string action, PolicyCommand command, CancellationToken ct) =>
        transaction.ExecuteSerializableAsync<object?>(async token =>
        {
            // Serialize with operators and reference disclosures before the first snapshot.
            await store.LockForChangeAsync(token);
            var (source, view) = await LoadAsync(token);
            if (view.Binding == null || command.Binding != view.Binding) throw new ExternalReferenceException(409);
            var allowed = action switch
            {
                "Requested" => view.CanRequest && command.RequestId == null,
                "Withdrawn" => view.Pending is { CanWithdraw: true } pending && pending.Id == command.RequestId,
                "Approved" => view.CanApprove && view.Pending?.Id == command.RequestId,
                "Suspended" => view.CanSuspend && command.RequestId == null,
                _ => false
            };
            if (!allowed) throw new ExternalReferenceException(409);
            await store.ApplyAsync(source.Sequence, action, command.RequestId, token);
            if (action == "Approved")
            {
                var renewed = await policies.CurrentAsync(tenant.TenantId, source.Clause, source.Obligation, token);
                if (renewed == null || renewed.Revision != source.Revision + 1 ||
                    renewed.ExpiresAt != view.Pending!.ProposedExpiry || renewed.Mode != view.Mode)
                    throw new ExternalReferenceException(409);
            }
            if (notifications != null)
                await notifications.ChangedAsync(tenant.TenantId, action, source.Request, token);
            var eventType = "EvidencePolicy" + action;
            await audit.WriteAsync(tenant.TenantId, tenant.UserId, AuditAction.Updated, "EvidencePolicy",
                tenant.TenantId.ToString(), eventType, new Dictionary<string, string>
                {
                    ["eventType"] = eventType,
                    ["policyRevision"] = source.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)
                }, token);
            return null;
        }, ct);
}
