namespace Gccs.Application.Evidence;

public interface IExternalReferenceRepository
{
    Task<Guid?> FindContractAsync(Guid contractClauseId, string obligationId, CancellationToken ct);
    Task<IReadOnlyList<ExternalMember>> MembersAsync(CancellationToken ct);
    Task<IReadOnlyList<ExternalReferenceRecord>> ListAsync(Guid contractClauseId, string obligationId, CancellationToken ct);
    Task<IReadOnlySet<Guid>> InvalidatedAsync(Guid clause, string obligation, CancellationToken ct);
    Task<ExternalReferenceRecord?> FindAsync(Guid id, CancellationToken ct);
    Task SaveAsync(ExternalReferenceRecord value, int? expectedRevision, CancellationToken ct);
}

public sealed record ExternalMember(Guid MembershipId, Guid UserId, string DisplayName, string RoleName);

// Internal persistence contract. Never return or log this record as a response.
public sealed record ExternalReferenceRecord(
    Guid Id, Guid TenantId, Guid ContractId, Guid ContractClauseId, string ObligationId,
    Guid CustodianMembershipId, Guid ReviewerMembershipId, Guid Code, string State, string? Outcome,
    DateOnly? DueAt, string PolicyBinding, int Revision, DateTimeOffset CreatedAt, Guid CreatedBy,
    DateTimeOffset UpdatedAt, Guid UpdatedBy, Guid RequestId)
{
    public int AssignedRequirements { get; init; }
    public int AcceptedRequirements { get; init; }
    public override string ToString() => nameof(ExternalReferenceRecord);
}
