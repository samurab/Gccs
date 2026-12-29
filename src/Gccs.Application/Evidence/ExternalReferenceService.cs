using Gccs.Application.Audit;
using Gccs.Application.Common;
using Gccs.Application.NoCui;
using Gccs.Application.Security;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;
using Gccs.Domain.Evidence;
using Gccs.Domain.Identity;

namespace Gccs.Application.Evidence;

public sealed class ExternalReferenceService(
    ICurrentTenantContext tenant, IExternalReferenceRepository repository, IExternalReferencePolicy policies,
    NoCuiAcknowledgementStatusService acknowledgement, ContentClassificationPolicy classification,
    IApplicationTransaction transaction, IAuditEventWriter audit, TimeProvider clock)
{
    internal sealed record Access(Guid ContractId, ExternalMember Actor, IReadOnlyList<ExternalMember> Members,
        ExternalReferencePolicy Policy, DateTimeOffset Now, IReadOnlySet<Guid> Invalidated)
    {
        public int Applicable { get; } = EvidenceRequirement.Applicable(Policy.Requirements ?? []);
        public DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
        public bool CanManage => Has(Actor, Permission.ManageEvidence);
        public bool Assigned(Guid custodian, Guid reviewer) =>
            custodian != reviewer && Members.Any(m => m.MembershipId == custodian && Has(m, Permission.ManageEvidence)) &&
            Members.Any(m => m.MembershipId == reviewer && Has(m, Permission.ApproveEvidence));

        public ExternalReferenceCandidate[] Candidates(Permission permission) => !CanManage ? [] :
            Members.Where(m => Has(m, permission)).Select(m => new ExternalReferenceCandidate(m.MembershipId, m.DisplayName)).ToArray();

        public ExternalReferenceLifecycle Lifecycle(ExternalReferenceRecord row) =>
            row.State != "Retired" && ((row.AssignedRequirements & ~Applicable) != 0 ||
                Invalidated.Contains(row.Id) || !Assigned(row.CustodianMembershipId, row.ReviewerMembershipId))
                ? new ExternalReferenceLifecycle("ReissueRequired", null)
                : new ExternalReferenceLifecycle(row.State, row.DueAt).Effective(row.PolicyBinding == Policy.Binding, Today);

        public ExternalReferenceSummary Summary(ExternalReferenceRecord row)
        {
            var life = Lifecycle(row);
            var map = life.RequiresMapping && Actor.MembershipId == row.CustodianMembershipId;
            var review = life.AllowsReview && Actor.MembershipId == row.ReviewerMembershipId;
            return new(row.Id, row.Revision, life.State, row.CustodianMembershipId, row.ReviewerMembershipId,
                life.DueAt, map || review, (map || review) && Policy.Mode == "ApprovedPortal",
                map, review, CanManage && row.State != "Retired",
                EvidenceRequirement.Codes(row.AssignedRequirements & Applicable),
                life.State == "Reviewed" && life.DueAt > Today ? EvidenceRequirement.Codes(row.AcceptedRequirements) : []);
        }
    }

    private static bool Has(ExternalMember member, Permission permission) =>
        RoleCatalog.GetPermissions(member.RoleName).Contains(permission);

    private async Task<Access> AuthorizeAsync(Guid clause, string obligation, CancellationToken ct)
    {
        var policy = await policies.CurrentAsync(tenant.TenantId, clause, obligation, ct) ?? throw new ExternalReferenceException(404);
        var contract = await repository.FindContractAsync(clause, obligation, ct) ?? throw new ExternalReferenceException(404);
        var members = await repository.MembersAsync(ct);
        var actor = members.SingleOrDefault(m => m.UserId == tenant.UserId);
        if (actor == null || !Has(actor, Permission.ViewContracts) || !Has(actor, Permission.ViewObligations) ||
            !Has(actor, Permission.ViewEvidence)) throw new ExternalReferenceException(403);
        var notice = await acknowledgement.GetCurrentStatusAsync(ct);
        if (!notice.IsAcknowledged || notice.TenantId != tenant.TenantId || notice.AcknowledgedByUserId != tenant.UserId ||
            notice.NoticeVersion != NoCuiNotice.CurrentVersion) throw new ExternalReferenceException(403);
        await classification.EnsureAllowedAsync(ContentClassificationPolicy.DefaultUnclassified(),
            TenantDataHandlingWorkflow.EvidenceUpload, tenant.UserId, "Contract", contract.ToString(), ct);
        EnsureFresh(policy, ct);
        return new(contract, actor, members, policy, clock.GetUtcNow(), await repository.InvalidatedAsync(clause, obligation, ct));
    }

    private void EnsureFresh(ExternalReferencePolicy policy, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (policy.ExpiresAt <= clock.GetUtcNow()) throw new ExternalReferenceException(409);
    }

    public Task<ExternalReferenceList> ListAsync(Guid contractClauseId, string obligationId, CancellationToken ct) =>
        transaction.ExecuteSerializableAsync(async token =>
        {
            await policies.LockAsync(token);
            var access = await AuthorizeAsync(contractClauseId, obligationId, token);
            var rows = await repository.ListAsync(contractClauseId, obligationId, token);
            EnsureFresh(access.Policy, token);
            var items = rows.Select(access.Summary).ToArray();
            var coverage = (access.Policy.Requirements ?? [])
                .Select(rule => rule.Evaluate(items.Select(item => (item.Id, item.AcceptedRequirementCodes))))
                .ToArray();
            return new ExternalReferenceList(access.Policy.Mode, access.Policy.Binding, access.Policy.ExpiresAt,
                access.CanManage, access.Candidates(Permission.ManageEvidence), access.Candidates(Permission.ApproveEvidence),
                items, coverage);
        }, ct);

    public Task CreateAsync(Guid contractClauseId, string obligationId, CreateExternalReference request, CancellationToken ct) =>
        transaction.ExecuteSerializableAsync(async token =>
        {
            await policies.LockAsync(token);
            var access = await AuthorizeAsync(contractClauseId, obligationId, token);
            if (!access.CanManage) throw new ExternalReferenceException(403);
            if (request.PolicyBinding != access.Policy.Binding) throw new ExternalReferenceException(409);
            if (request.RequestId == Guid.Empty || !access.Assigned(request.CustodianMembershipId, request.ReviewerMembershipId))
                throw new ExternalReferenceException(400);
            var row = new ExternalReferenceRecord(Guid.NewGuid(), tenant.TenantId, access.ContractId, contractClauseId,
                obligationId, request.CustodianMembershipId, request.ReviewerMembershipId, Guid.NewGuid(), "PendingMapping",
                null, null, access.Policy.Binding, 1, access.Now, tenant.UserId, access.Now, tenant.UserId, request.RequestId)
            {
                AssignedRequirements = EvidenceRequirement.Select(request.RequirementCodes, access.Applicable)
                    ?? throw new ExternalReferenceException(400)
            };
            await repository.SaveAsync(row, null, token);
            await AuditAsync(row, access.Policy.Revision, AuditAction.Created, "ExternalReferenceCreated", token);
            EnsureFresh(access.Policy, token);
            return true;
        }, ct);

    public Task<object?> ExecuteAsync(Guid id, string action, ExternalReferenceCommand request, CancellationToken ct,
        string[]? classification = null) =>
        transaction.ExecuteSerializableAsync<object?>(async token =>
        {
            await policies.LockAsync(token);
            var row = await repository.FindAsync(id, token) ?? throw new ExternalReferenceException(404);
            var access = await AuthorizeAsync(row.ContractClauseId, row.ObligationId, token);
            if (row.TenantId != tenant.TenantId || row.ContractId != access.ContractId) throw new ExternalReferenceException(404);
            if (request.PolicyBinding != access.Policy.Binding || row.Revision != request.Revision)
                throw new ExternalReferenceException(409);
            var summary = access.Summary(row);
            var allowed = action switch
            {
                "reveal-code" => summary.CanReveal,
                "prepare-portal" => summary.CanPreparePortal,
                "confirm-mapping" => summary.CanConfirmMapping,
                "review" => summary.CanReview,
                "retire" => summary.CanRetire,
                _ => false
            };
            if (!allowed) throw new ExternalReferenceException(403);

            // A previously unclassified reference may be assigned only during custodian confirmation.
            var assigned = row.AssignedRequirements;
            if (action == "confirm-mapping" && assigned == 0)
                assigned = EvidenceRequirement.Select(classification, access.Applicable) ?? throw new ExternalReferenceException(400);
            else if (classification != null) throw new ExternalReferenceException(400);

            var accepted = 0;
            if (action == "review" && request.Outcome == "Reviewed")
            {
                if (assigned == 0 && access.Applicable != 0) throw new ExternalReferenceException(409);
                accepted = EvidenceRequirement.Select(request.AcceptedRequirementCodes, assigned)
                    ?? throw new ExternalReferenceException(400);
            }
            else if (request.AcceptedRequirementCodes != null) throw new ExternalReferenceException(400);

            if (action is "reveal-code" or "prepare-portal")
            {
                var reveal = action == "reveal-code";
                await AuditAsync(row, access.Policy.Revision, AuditAction.Viewed, reveal ? "ReferenceCodeRevealed" : "PortalHandoffPrepared", token);
                EnsureFresh(access.Policy, token);
                if (reveal) return new { code = row.Code };
                var deadline = clock.GetUtcNow().AddSeconds(30);
                return new { url = access.Policy.PortalUrl, expiresAt = deadline < access.Policy.ExpiresAt ? deadline : access.Policy.ExpiresAt };
            }

            var next = access.Lifecycle(row).Transition(action, request.Outcome, request.ReviewDueAt, access.Today)
                ?? throw new ExternalReferenceException(400);
            var updated = row with
            {
                AssignedRequirements = assigned, AcceptedRequirements = accepted,
                State = next.State, Outcome = request.Outcome, DueAt = next.DueAt,
                PolicyBinding = action == "confirm-mapping" ? access.Policy.Binding : row.PolicyBinding,
                Revision = checked(row.Revision + 1), UpdatedAt = access.Now, UpdatedBy = tenant.UserId
            };
            await repository.SaveAsync(updated, row.Revision, token);
            await AuditAsync(updated, access.Policy.Revision, AuditAction.Updated, "ExternalReference" + next.State, token);
            EnsureFresh(access.Policy, token);
            return null;
        }, ct);

    private Task AuditAsync(ExternalReferenceRecord row, int policyRevision, AuditAction action,
        string eventType, CancellationToken ct)
    {
        var metadata = new Dictionary<string, string>
        {
            ["eventType"] = eventType,
            ["revision"] = row.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["policyRevision"] = policyRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["state"] = row.State
        };
        if (action != AuditAction.Viewed && row.State != "Retired" && row.AssignedRequirements != 0)
        {
            metadata["requirementCodes"] = string.Join(",", EvidenceRequirement.Codes(row.AssignedRequirements));
            metadata["acceptedRequirementCodes"] = string.Join(",", EvidenceRequirement.Codes(row.AcceptedRequirements));
        }
        if (action == AuditAction.Updated && row.State == "Reviewed" && row.DueAt is { } due)
            metadata["reviewDueAt"] = due.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        return audit.WriteAsync(tenant.TenantId, tenant.UserId, action, "ExternalReference", row.Id.ToString(),
            eventType, metadata, ct);
    }
}
