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
public sealed class PortalConfigurationEnabled;
public sealed record PortalProposal(Guid Id, string Url, DateTimeOffset DecisionDeadline, string RequesterName,
    bool CanApprove, bool CanWithdraw, bool CanReject);
public sealed record PortalConfiguration(string Host, string? CurrentUrl, bool CanRequest, PortalProposal? Pending);
public sealed record AdministrationView(string Status, string? Mode, int Revision, string? Binding,
    DateTimeOffset? ExpiresAt, int ReconfirmationCount, Renewal? Pending, bool CanRequest,
    bool CanApprove, bool CanSuspend, PolicyEvent[] History, PortalConfiguration? Portal = null);
public sealed record PolicyCommand(string Binding, Guid? RequestId = null);

// Internal only. Never serialize the underlying policy, scope keys or actors to the browser.
public sealed record AdministrationSource(long Sequence, int Revision, Guid Clause, string Obligation,
    ExternalReferencePolicy? Policy, PolicyRequest? Request, PolicyEvent[] History);
public sealed record PolicyRequest(Guid Id, Guid Actor, Guid Membership, DateTimeOffset RequestedAt, DateTimeOffset ProposedExpiry, string? PortalUrl = null);
public interface IEvidenceAdministrationStore
{
    Task LockForChangeAsync(CancellationToken ct);
    Task<AdministrationSource> ReadAsync(CancellationToken ct);
    bool ValidDestination(string host, string url);
    Task ApplyPortalAsync(long source, string action, Guid? requestId, string? page, CancellationToken ct);
    Task ApplyAsync(long source, string action, Guid? requestId, CancellationToken ct);
}

public sealed class EvidenceAdministration(ICurrentTenantContext tenant, IExternalReferenceRepository repository,
    IExternalReferencePolicy policies, IEvidenceAdministrationStore store,
    NoCuiAcknowledgementStatusService acknowledgement, ContentClassificationPolicy classification,
    IApplicationTransaction transaction, IAuditEventWriter audit, TimeProvider clock,
    IEvidenceRenewalNotifications? notifications = null, PortalConfigurationEnabled? portalConfiguration = null)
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

        var setup = policy.Mode == "PortalSetup";
        if (setup && portalConfiguration == null) throw new ExternalReferenceException(404);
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
        var windowOpen = !setup && policy.RenewalWindowOpen(now);
        PortalProposal? proposal = null;
        if (source.Request is { } req && req.RequestedAt.AddHours(24) > now)
        {
            var requester = members.SingleOrDefault(x => x.UserId == req.Actor && x.MembershipId == req.Membership);
            var name = requester?.DisplayName ?? "Former member";
            var own = actor.MembershipId == req.Membership && actor.UserId == req.Actor;
            var independent = actor.UserId != req.Actor && actor.MembershipId != req.Membership;
            if (req.PortalUrl != null)
            {
                if (policy.ExpiresAt > now)
                    proposal = new(req.Id, req.PortalUrl, req.ProposedExpiry, name,
                        independent && requester != null && Admin(requester), own, independent);
            }
            else
            {
                pending = new(req.Id, req.ProposedExpiry, req.RequestedAt.AddHours(24), req.Actor == tenant.UserId, name, own);
                canApprove = windowOpen && independent && requester != null && Admin(requester);
            }
        }
        var portal = portalConfiguration != null && policy.PortalHost is { } host
            ? new PortalConfiguration(host, policy.PortalUrl, policy.ExpiresAt > now && pending == null && proposal == null, proposal)
            : null;
        return (source, new(policy.ExpiresAt <= now ? "Expired" : setup ? "Unconfigured" : "Active", policy.Mode,
            source.Revision, policy.Binding, policy.ExpiresAt, count, pending, windowOpen && pending == null && proposal == null,
            canApprove, !setup, source.History, portal));
    }

    public Task ChangeAsync(string action, PolicyCommand command, CancellationToken ct, string? url = null) =>
        transaction.ExecuteSerializableAsync<object?>(async token =>
        {
            // Serialize with operators and reference disclosures before the first snapshot.
            await store.LockForChangeAsync(token);
            var (source, view) = await LoadAsync(token);
            if (view.Binding == null || command.Binding != view.Binding) throw new ExternalReferenceException(409);
            var portal = view.Portal;
            var proposal = portal?.Pending;
            var allowed = action switch
            {
                "PortalRequested" => portal is { CanRequest: true } && command.RequestId == null && url != null &&
                    store.ValidDestination(portal.Host, url) && !string.Equals(portal.CurrentUrl, url, StringComparison.OrdinalIgnoreCase),
                "PortalApproved" => url == null && proposal is { CanApprove: true } && proposal.Id == command.RequestId,
                "PortalRejected" => url == null && proposal is { CanReject: true } && proposal.Id == command.RequestId,
                "PortalWithdrawn" => url == null && proposal is { CanWithdraw: true } && proposal.Id == command.RequestId,
                "Requested" => view.CanRequest && command.RequestId == null,
                "Withdrawn" => view.Pending is { CanWithdraw: true } pending && pending.Id == command.RequestId,
                "Approved" => view.CanApprove && view.Pending?.Id == command.RequestId,
                "Suspended" => view.CanSuspend && command.RequestId == null,
                _ => false
            };
            if (!allowed) throw new ExternalReferenceException(409);
            if (action.StartsWith("Portal", StringComparison.Ordinal))
            {
                var page = url == null ? null : url[("https://" + portal!.Host).Length..];
                await store.ApplyPortalAsync(source.Sequence, action, command.RequestId, page, token);
                if (action == "PortalApproved")
                {
                    var updated = await policies.CurrentAsync(tenant.TenantId, source.Clause, source.Obligation, token);
                    if (updated == null || updated.Revision != source.Revision + 1 || updated.Mode != "ApprovedPortal" ||
                        updated.PortalUrl != proposal!.Url || updated.ExpiresAt != view.ExpiresAt)
                        throw new ExternalReferenceException(409);
                }
            }
            else await store.ApplyAsync(source.Sequence, action, command.RequestId, token);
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
            var metadata = new Dictionary<string, string>
            {
                ["eventType"] = eventType,
                ["policyRevision"] = source.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
            if (command.RequestId is { } id && action.StartsWith("Portal", StringComparison.Ordinal))
                metadata["decisionRequest"] = id.ToString();
            await audit.WriteAsync(tenant.TenantId, tenant.UserId, AuditAction.Updated, "EvidencePolicy",
                tenant.TenantId.ToString(), eventType, metadata, token);
            return null;
        }, ct);
}
