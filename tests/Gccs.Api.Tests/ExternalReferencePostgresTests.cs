using System.Text.Json;
using Gccs.Application.Common;
using Gccs.Application.Evidence;
using Gccs.Application.NoCui;
using Gccs.Application.Security;
using Gccs.Domain.Common;
using Gccs.Domain.Companies;
using Gccs.Domain.Contracts;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure.Evidence;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Gccs.Api.Tests;

[Trait("Category", "PostgresIntegration")]
public sealed class ExternalReferencePostgresTests
{
    private sealed record Actor(Guid TenantId, Guid UserId) : ICurrentTenantContext
    {
        public string UserEmail => "test@example.test";
    }

    private static GccsDbContext Database() => new(new DbContextOptionsBuilder<GccsDbContext>()
        .UseGccsPostgres(Environment.GetEnvironmentVariable("GCCS_TEST_POSTGRES_CONNECTION")!).Options);

    internal static async Task InstallAsync(GccsDbContext db)
    {
        await PostgresTestDatabase.MigrateAsync(db);
        var path = Path.Combine(AppContext.BaseDirectory, "customer-held-reference-protections.sql");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(path));
    }

    private static TenantEntity Tenant() => new()
    {
        Id = Guid.NewGuid(), Status = TenantStatus.Active, Name = "Synthetic", DataPosture = TenantDataPosture.NoCui
    };

    [PostgresFact]
    public async Task Policies_are_append_only_and_global_stop_requires_fresh_tenant_approval()
    {
        await using var db = Database();
        await InstallAsync(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        var tenant = Tenant();
        db.Add(tenant);
        await db.SaveChangesAsync();
        var clause = Guid.NewGuid();
        var reader = new ExternalReferencePolicyReader(db, TimeProvider.System);
        await reader.LockAsync(default);
        Task<ExternalReferencePolicy?> Read() => reader.CurrentAsync(tenant.Id, clause, "synthetic", default);
        Task Append(Guid? scope, string payload) => db.Database.ExecuteSqlAsync(
            $"INSERT INTO gccs.external_reference_policies (tenant_id, payload) VALUES ({scope}, {payload})");
        string Settings(int revision) => JsonSerializer.Serialize(new
        {
            tenantId = tenant.Id, contractClauseId = clause, obligationId = "synthetic",
            enabled = true, mode = "ManualLookup", revision, expiresAt = DateTime.UtcNow.AddDays(1),
            approvalId = $"test-{revision}", noticeVersion = NoCuiNotice.CurrentVersion,
            manualTransferApproved = true, procedureId = "test"
        });

        Assert.Null(await Read());
        await Append(null, "Enabled");
        await Append(tenant.Id, Settings(1));
        var original = Assert.IsType<ExternalReferencePolicy>(await Read());
        Assert.Null(original.PortalUrl);
        await tx.CreateSavepointAsync("protected");
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE gccs.external_references DISABLE TRIGGER preserve_retired_external_reference");
        Assert.Null(await Read());
        await tx.RollbackToSavepointAsync("protected");
        Assert.Equal(original, await Read());
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE gccs.external_references DISABLE TRIGGER guard_reference_requirements");
        Assert.Null(await Read());
        var installer = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "customer-held-reference-protections.sql"));
        var rejected = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(installer));
        Assert.Equal(PostgresErrorCodes.RaiseException, rejected.SqlState);
        Assert.Contains("Incomplete reference requirement protections", rejected.MessageText);
        await tx.RollbackToSavepointAsync("protected");
        await Append(null, "Disabled");
        Assert.Null(await Read());
        await Append(null, "Enabled");
        Assert.Null(await Read());
        await Append(tenant.Id, Settings(1));
        Assert.Null(await Read());
        await Append(tenant.Id, Settings(3).Replace("test-3", "test-1"));
        Assert.Null(await Read());
        await Append(tenant.Id, Settings(4));
        Assert.NotEqual(original.Binding, Assert.IsType<ExternalReferencePolicy>(await Read()).Binding);
        await Append(tenant.Id, "{");
        Assert.Null(await Read());
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.external_reference_policies SET payload = 'Enabled' WHERE tenant_id = {tenant.Id}"));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        await tx.RollbackAsync();
    }

    [PostgresFact]
    public async Task Policy_journal_is_immutable_and_missing_guards_or_public_execution_fail_closed()
    {
        await using var db = Database();
        await InstallAsync(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        var installer = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "customer-held-reference-protections.sql"));
        await tx.CreateSavepointAsync("safe");
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE gccs.evidence_policy_actions SET action='Approved' WHERE false"));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        await tx.RollbackToSavepointAsync("safe");
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE gccs.evidence_policy_actions DISABLE TRIGGER preserve_evidence_policy_actions");
        var disabled = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(installer));
        Assert.Contains("Incomplete evidence policy action protections", disabled.MessageText);
        await tx.RollbackToSavepointAsync("safe");
        var protectedWithdrawal = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE gccs.evidence_policy_withdrawals SET occurred_at=now() WHERE false"));
        Assert.Equal(PostgresErrorCodes.RaiseException, protectedWithdrawal.SqlState);
        await tx.RollbackToSavepointAsync("safe");
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE gccs.evidence_policy_withdrawals DISABLE TRIGGER preserve_evidence_policy_withdrawals");
        var missing = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(installer));
        Assert.Contains("Incomplete evidence policy withdrawal protections", missing.MessageText);
        await tx.RollbackToSavepointAsync("safe");
        await db.Database.ExecuteSqlRawAsync(
            "GRANT EXECUTE ON FUNCTION gccs.apply_evidence_policy_action(uuid,uuid,bigint,text,uuid) TO PUBLIC");
        var exposed = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(installer));
        Assert.Contains("Evidence policy writer cannot be public", exposed.MessageText);
        await tx.RollbackAsync();
    }

    [PostgresFact]
    public async Task Scope_identity_revision_and_retirement_are_enforced_by_Postgres()
    {
        await using var db = Database();
        await InstallAsync(db);
        await using var tx = await db.Database.BeginTransactionAsync();
        var tenant = Tenant();
        var other = Tenant();
        var contract = new ContractEntity { Id = Guid.NewGuid(), TenantId = tenant.Id,
            DataHandlingPosture = DataHandlingPosture.NoFciOrCui, Status = ContractStatus.Active };
        var sibling = new ContractEntity { Id = Guid.NewGuid(), TenantId = tenant.Id,
            ContractNumber = "another", Status = ContractStatus.Active };
        var clause = new ContractClauseEntity { Id = Guid.NewGuid(), ContractId = contract.Id };
        var siblingClause = new ContractClauseEntity { Id = Guid.NewGuid(), ContractId = sibling.Id };
        var obligation = new ObligationEntity { Id = Guid.NewGuid().ToString(), ReviewState = ReviewState.Published };
        var mapping = new ContractClauseObligationEntity { ContractClauseId = clause.Id, ObligationId = obligation.Id };
        var siblingMapping = new ContractClauseObligationEntity { ContractClauseId = siblingClause.Id, ObligationId = obligation.Id };
        TenantMembershipEntity Member(Guid scope)
        {
            var user = new UserEntity { Id = Guid.NewGuid(), TenantId = scope, Status = UserStatus.Active,
                Email = $"{Guid.NewGuid():N}@example.test" };
            db.Add(user);
            return new TenantMembershipEntity { Id = Guid.NewGuid(), TenantId = scope, UserId = user.Id,
                Status = MembershipStatus.Active, RoleName = RoleCatalog.ComplianceManager };
        }
        var custodian = Member(tenant.Id);
        var reviewer = Member(tenant.Id);
        var outsider = Member(other.Id);
        db.AddRange(tenant, other, contract, clause, obligation, mapping, custodian, reviewer, outsider);
        db.AddRange(sibling, siblingClause, siblingMapping);
        await db.SaveChangesAsync();
        var repository = new EfExternalReferenceRepository(db, new Actor(tenant.Id, custodian.UserId));
        Assert.Equal(contract.Id, await repository.FindContractAsync(clause.Id, obligation.Id, default));
        Assert.Equal(2, (await repository.MembersAsync(default)).Count);
        var now = DateTimeOffset.UtcNow;
        var row = new ExternalReferenceRecord(Guid.NewGuid(), tenant.Id, contract.Id, clause.Id, obligation.Id,
            custodian.Id, reviewer.Id, Guid.NewGuid(), "PendingMapping", null, null, new string('A', 64), 1,
            now, custodian.UserId, now, custodian.UserId, Guid.NewGuid());

        async Task Rejected(ExternalReferenceRecord invalid, string expected)
        {
            db.Add(invalid);
            var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(expected, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
            db.ChangeTracker.Clear();
        }

        await Rejected(row with { ReviewerMembershipId = outsider.Id }, PostgresErrorCodes.ForeignKeyViolation);
        await Rejected(row with { CustodianMembershipId = outsider.Id }, PostgresErrorCodes.ForeignKeyViolation);
        await Rejected(row with { ObligationId = "wrong" }, PostgresErrorCodes.ForeignKeyViolation);
        await Rejected(row with { ContractId = sibling.Id }, PostgresErrorCodes.ForeignKeyViolation);
        await Rejected(row with { ContractClauseId = siblingClause.Id }, PostgresErrorCodes.ForeignKeyViolation);
        await Rejected(row with { TenantId = other.Id }, PostgresErrorCodes.ForeignKeyViolation);
        await Rejected(row with { ReviewerMembershipId = custodian.Id }, PostgresErrorCodes.CheckViolation);
        await Rejected(row with { AssignedRequirements = 32 }, PostgresErrorCodes.CheckViolation);
        await Rejected(row with { AssignedRequirements = 1, AcceptedRequirements = 1 }, PostgresErrorCodes.RaiseException);
        await repository.SaveAsync(row, null, default);
        await tx.CreateSavepointAsync("before_classification");
        // The old application omits the two new fields during a rolling upgrade.
        var legacyId = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO gccs.external_references
                (id, tenant_id, contract_id, contract_clause_id, obligation_id, custodian_membership_id,
                 reviewer_membership_id, code, state, policy_binding, revision, created_at, created_by,
                 updated_at, updated_by, request_id)
            SELECT {legacyId}, tenant_id, contract_id, contract_clause_id, obligation_id, custodian_membership_id,
                reviewer_membership_id, {Guid.NewGuid()}, state, policy_binding, revision, created_at, created_by,
                updated_at, updated_by, {Guid.NewGuid()} FROM gccs.external_references WHERE id = {row.Id}
            """);
        Assert.True(await repository.FindAsync(legacyId, default) is { AssignedRequirements: 0, AcceptedRequirements: 0 });
        var classified = row with { Id = Guid.NewGuid(), Code = Guid.NewGuid(), RequestId = Guid.NewGuid(),
            AssignedRequirements = 1 };
        await repository.SaveAsync(classified, null, default);
        await tx.CreateSavepointAsync("assignment");
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.external_references SET assigned_requirements = 2, revision = 2 WHERE id = {classified.Id}"));
        await tx.RollbackToSavepointAsync("assignment");
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.external_references SET state = 'Reviewed', outcome = 'Reviewed', due_at = CURRENT_DATE + 1, accepted_requirements = 2, revision = 2 WHERE id = {classified.Id}"));
        await tx.RollbackToSavepointAsync("before_classification");
        db.ChangeTracker.Clear();
        Assert.Empty(await repository.ListAsync(siblingClause.Id, obligation.Id, default));
        await Rejected(row with { Id = Guid.NewGuid(), RequestId = Guid.NewGuid() }, PostgresErrorCodes.UniqueViolation);
        await Assert.ThrowsAsync<ApplicationConcurrencyException>(() =>
            repository.SaveAsync(row with { Id = Guid.NewGuid(), Code = Guid.NewGuid() }, null, default));
        db.ChangeTracker.Clear();
        var otherRepository = new EfExternalReferenceRepository(db, new Actor(other.Id, outsider.UserId));
        Assert.Null(await otherRepository.FindAsync(row.Id, default));
        Assert.Null(await otherRepository.FindContractAsync(clause.Id, obligation.Id, default));
        await VerifyAssignmentRevocationAsync(db, repository, otherRepository, row, reviewer.UserId, other.Id);

        // Exercise the database FK without client-side relationship fixup of reissued rows.
        db.ChangeTracker.Clear();
        db.Remove(mapping);
        var removal = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var restriction = Assert.IsType<PostgresException>(removal.InnerException);
        // PostgreSQL 18 distinguishes ON DELETE RESTRICT from a foreign-key violation.
        Assert.Contains(restriction.SqlState, new[] { PostgresErrorCodes.ForeignKeyViolation, PostgresErrorCodes.RestrictViolation });
        Assert.Equal("FK_external_references_contract_clause_obligations_contract_cl~", restriction.ConstraintName);
        db.ChangeTracker.Clear();

        // Keep a stale tracked instance while an intervening statement wins at the database.
        await db.Set<ExternalReferenceRecord>().SingleAsync(x => x.Id == row.Id);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.external_references SET state = 'Retired', revision = 2 WHERE id = {row.Id}");
        await Assert.ThrowsAsync<ApplicationConcurrencyException>(() =>
            repository.SaveAsync(row with { Revision = 2, State = "MappingConfirmed" }, 1, default));
        db.ChangeTracker.Clear();
        Assert.Equal("Retired", (await repository.FindAsync(row.Id, default))!.State);
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.external_references SET state = 'MappingConfirmed', revision = 3 WHERE id = {row.Id}"));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        await tx.RollbackAsync();
    }

    private static async Task VerifyAssignmentRevocationAsync(GccsDbContext db,
        EfExternalReferenceRepository repository, EfExternalReferenceRepository otherRepository,
        ExternalReferenceRecord row, Guid reviewerUserId, Guid otherTenant)
    {
        Task<IReadOnlySet<Guid>> Invalidated() =>
            repository.InvalidatedAsync(row.ContractClauseId, row.ObligationId, default);
        async Task<Guid> Reissue()
        {
            var next = row with { Id = Guid.NewGuid(), Code = Guid.NewGuid(), RequestId = Guid.NewGuid() };
            await repository.SaveAsync(next, null, default);
            Assert.DoesNotContain(next.Id, await Invalidated());
            return next.Id;
        }

        var independent = new TenantMembershipEntity
        {
            Id = Guid.NewGuid(), TenantId = otherTenant, UserId = reviewerUserId,
            Status = MembershipStatus.Active, RoleName = RoleCatalog.Admin
        };
        db.Add(independent);
        await db.SaveChangesAsync();
        independent.Status = MembershipStatus.Suspended;
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.tenant_memberships SET last_accessed_at = now() WHERE id = {row.ReviewerMembershipId}");
        Assert.Empty(await Invalidated());

        await db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.tenant_memberships SET status = 'Deactivated' WHERE id = {row.ReviewerMembershipId}");
        await db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.tenant_memberships SET status = 'Active' WHERE id = {row.ReviewerMembershipId}");
        Assert.Equal(row.Id, Assert.Single(await Invalidated()));
        Assert.Empty(await otherRepository.InvalidatedAsync(row.ContractClauseId, row.ObligationId, default));
        Assert.Empty(await repository.InvalidatedAsync(Guid.NewGuid(), row.ObligationId, default));

        var second = await Reissue();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.tenant_memberships SET role_name = 'Advisor' WHERE id = {row.CustodianMembershipId}");
        await db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.tenant_memberships SET role_name = {RoleCatalog.ComplianceManager} WHERE id = {row.CustodianMembershipId}");
        Assert.Contains(second, await Invalidated());

        var third = await Reissue();
        await db.Database.ExecuteSqlAsync($"UPDATE gccs.users SET status = 'Disabled' WHERE id = {reviewerUserId}");
        await db.Database.ExecuteSqlAsync($"UPDATE gccs.users SET status = 'Active' WHERE id = {reviewerUserId}");
        var invalidated = await Invalidated();
        Assert.Contains(third, invalidated);
        Assert.Equal(3, invalidated.Count);
    }
}
