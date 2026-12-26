using Gccs.Application.Common;
using Gccs.Application.Evidence;
using Gccs.Application.Security;
using Gccs.Domain.Common;
using Gccs.Domain.Contracts;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gccs.Infrastructure.Evidence;

public sealed class EfExternalReferenceRepository(GccsDbContext db, ICurrentTenantContext tenant)
    : IExternalReferenceRepository
{
    private IQueryable<ExternalReferenceRecord> References =>
        db.Set<ExternalReferenceRecord>().Where(x => x.TenantId == tenant.TenantId);

    public Task<Guid?> FindContractAsync(Guid contractClauseId, string obligationId, CancellationToken ct) =>
        db.Set<ContractClauseObligationEntity>().AsNoTracking()
            .Where(x => x.ContractClauseId == contractClauseId && x.ObligationId == obligationId &&
                x.ContractClause != null && x.ContractClause.RemovedAt == null &&
                x.ContractClause.Contract != null && x.ContractClause.Contract.TenantId == tenant.TenantId &&
                x.ContractClause.Contract.Status == ContractStatus.Active &&
                x.Obligation != null && x.Obligation.ReviewState == ReviewState.Published)
            .Select(x => (Guid?)x.ContractClause!.ContractId)
            .SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<ExternalMember>> MembersAsync(CancellationToken ct)
    {
        var members = await db.TenantMemberships.AsNoTracking()
            .Where(x => x.TenantId == tenant.TenantId && x.Status == MembershipStatus.Active &&
                x.Tenant != null && x.Tenant.DataPosture == TenantDataPosture.NoCui &&
                (x.Tenant.Status == TenantStatus.Active || x.Tenant.Status == TenantStatus.Trialing) &&
                x.User != null && x.User.Status == UserStatus.Active)
            .OrderBy(x => x.User!.DisplayName).ThenBy(x => x.Id)
            .Select(x => new ExternalMember(x.Id, x.UserId, x.User!.DisplayName, x.RoleName))
            .ToArrayAsync(ct);

        // No expiring delegated access exists for this workflow.
        return members.Where(x => RoleCatalog.TryNormalizeRoleName(x.RoleName, out var role) &&
            role is RoleCatalog.Owner or RoleCatalog.Admin or RoleCatalog.ComplianceManager or RoleCatalog.Contributor)
            .ToArray();
    }

    public async Task<IReadOnlyList<ExternalReferenceRecord>> ListAsync(
        Guid contractClauseId, string obligationId, CancellationToken ct) =>
        await References.AsNoTracking()
            .Where(x => x.ContractClauseId == contractClauseId && x.ObligationId == obligationId)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToArrayAsync(ct);

    public Task<ExternalReferenceRecord?> FindAsync(Guid id, CancellationToken ct) =>
        References.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);

    public async Task SaveAsync(ExternalReferenceRecord value, int? expectedRevision, CancellationToken ct)
    {
        if (value.TenantId != tenant.TenantId || value.UpdatedBy != tenant.UserId)
            throw new InvalidOperationException("Invalid reference context.");

        if (expectedRevision is null)
        {
            if (value.CreatedBy != tenant.UserId || value.Revision != 1 || value.State != "PendingMapping")
                throw new InvalidOperationException("Invalid initial reference.");
            db.Add(value);
        }
        else
        {
            var current = await References.SingleOrDefaultAsync(x => x.Id == value.Id, ct);
            if (current is null || current.Revision != expectedRevision || current.State == "Retired" ||
                value.Revision != current.Revision + 1)
                throw new ApplicationConcurrencyException("Reference changed.", new DbUpdateConcurrencyException());

            // Only mutable lifecycle fields can change. Never repoint a code or transfer an assignment.
            db.Entry(current).CurrentValues.SetValues(new
            {
                value.State, value.Outcome, value.DueAt, value.PolicyBinding, value.Revision,
                value.UpdatedAt, value.UpdatedBy
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException ||
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ApplicationConcurrencyException("Reference changed or request already submitted.", ex);
        }
    }
}
