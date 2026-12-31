using Gccs.Domain.Evidence;

namespace Gccs.Application.Evidence;

public sealed record ExternalReferencePolicy(string Mode, int Revision, string Binding, string? PortalUrl, DateTimeOffset ExpiresAt,
    EvidenceRequirement[]? Requirements = null, string? PortalHost = null)
{
    // Recovery remains possible after expiry, subject to the same scope and approval checks.
    public bool RenewalWindowOpen(DateTimeOffset now) => ExpiresAt - now <= TimeSpan.FromDays(7);
}

public interface IExternalReferencePolicy
{
    Task LockAsync(CancellationToken ct) => Task.CompletedTask;
    Task<ExternalReferencePolicy?> CurrentAsync(Guid tenantId, Guid contractClauseId, string obligationId, CancellationToken ct);
}

public sealed record CreateExternalReference(string PolicyBinding, Guid RequestId, Guid CustodianMembershipId, Guid ReviewerMembershipId,
    string[]? RequirementCodes = null);
public sealed record ExternalReferenceCommand(int Revision, string PolicyBinding, string? Outcome = null, DateOnly? ReviewDueAt = null,
    string[]? AcceptedRequirementCodes = null);
public sealed record ExternalReferenceCandidate(Guid MembershipId, string DisplayName);
public sealed record ExternalReferenceSummary(Guid Id, int Revision, string State, Guid CustodianMembershipId,
    Guid ReviewerMembershipId, DateOnly? ReviewDueAt, bool CanReveal, bool CanPreparePortal, bool CanConfirmMapping,
    bool CanReview, bool CanRetire, string[] RequirementCodes, string[] AcceptedRequirementCodes);
public sealed record ExternalReferenceList(string Mode, string PolicyBinding, DateTimeOffset PolicyExpiresAt,
    bool CanCreate, ExternalReferenceCandidate[] Custodians, ExternalReferenceCandidate[] Reviewers, ExternalReferenceSummary[] Items,
    RequirementCoverage[] Coverage);

public sealed class ExternalReferenceException(int statusCode) : Exception("External reference request failed.")
{
    public int StatusCode => statusCode;
}
