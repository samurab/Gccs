using Gccs.Application.Common;
using Gccs.Application.Evidence;
using Gccs.Application.Security;
using Gccs.Domain.Common;
using Gccs.Domain.Companies;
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
                x.ContractClause.Contract.DataHandlingPosture == DataHandlingPosture.NoFciOrCui &&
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

    public async Task<IReadOnlySet<Guid>> InvalidatedAsync(Guid clause, string obligation, CancellationToken ct)
    {
        if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory") return new HashSet<Guid>();
        var invalidated = await db.Database.SqlQuery<Guid>($"""
            SELECT r.id AS "Value"
            FROM gccs.external_references r
            JOIN gccs.external_reference_invalidations i ON i.reference_id = r.id
            WHERE r.tenant_id = {tenant.TenantId} AND r.contract_clause_id = {clause}
                AND r.obligation_id = {obligation}
            """).ToArrayAsync(ct);
        return invalidated.ToHashSet();
    }

    public async Task SaveAsync(ExternalReferenceRecord value, int? expectedRevision, CancellationToken ct)
    {
        if (value.TenantId != tenant.TenantId || value.UpdatedBy != tenant.UserId)
            throw new InvalidOperationException("Invalid reference context.");

        if (expectedRevision is null)
        {
            if (value.CreatedBy != tenant.UserId || value.Revision != 1 || value.State != "PendingMapping")
                throw new InvalidOperationException("Invalid initial reference.");
            if (db.Database.IsNpgsql())
            {
                // A concurrent membership change must see this insert, or PostgreSQL must
                // abort our serializable transaction if that change won the race.
                var locked = await db.Database.SqlQuery<Guid>($"""
                    SELECT m.id AS "Value" FROM gccs.tenant_memberships m
                    JOIN gccs.users u ON u.id = m.user_id
                    WHERE m.tenant_id = {tenant.TenantId}
                        AND m.id IN ({value.CustodianMembershipId}, {value.ReviewerMembershipId})
                        AND m.status = 'Active' AND u.status = 'Active'
                    ORDER BY m.id FOR SHARE OF m, u
                    """).ToArrayAsync(ct);
                if (locked.Length != 2)
                    throw new ApplicationConcurrencyException("Reference assignment changed.", new DbUpdateConcurrencyException());
            }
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
                value.AssignedRequirements, value.AcceptedRequirements, value.UpdatedAt, value.UpdatedBy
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
