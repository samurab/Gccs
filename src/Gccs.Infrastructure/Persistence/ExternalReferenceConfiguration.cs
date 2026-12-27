using Gccs.Application.Evidence;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Gccs.Infrastructure.Persistence;

internal sealed class ExternalReferenceConfiguration : IEntityTypeConfiguration<ExternalReferenceRecord>
{
    public void Configure(EntityTypeBuilder<ExternalReferenceRecord> entity)
    {
        entity.ToTable("external_references", table =>
        {
            table.HasCheckConstraint("ck_external_reference_requirements",
                "assigned_requirements BETWEEN 0 AND 31 AND accepted_requirements BETWEEN 0 AND 31 AND (accepted_requirements & assigned_requirements) = accepted_requirements AND (accepted_requirements = 0 OR (state = 'Reviewed' AND outcome IS NOT DISTINCT FROM 'Reviewed' AND due_at IS NOT NULL)) AND (assigned_requirements = 0 OR state <> 'Reviewed' OR accepted_requirements <> 0)");
            table.HasCheckConstraint("ck_external_reference_people", "custodian_membership_id <> reviewer_membership_id");
            table.HasCheckConstraint("ck_external_reference_revision", "revision > 0");
            table.HasCheckConstraint("ck_external_reference_binding", "policy_binding ~ '^[A-F0-9]{64}$'");
            table.HasCheckConstraint("ck_external_reference_code",
                "code <> id AND code::text ~ '^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$'");
            table.HasCheckConstraint("ck_external_reference_state",
                "state IN ('PendingMapping','MappingConfirmed','Reviewed','NeedsAttention','UnableToReview','Retired')");
            table.HasCheckConstraint("ck_external_reference_outcome",
                "outcome IS NULL OR outcome IN ('Reviewed','NeedsAttention','UnableToReview')");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.ObligationId).HasMaxLength(160);
        entity.Property(x => x.State).HasMaxLength(32);
        entity.Property(x => x.Outcome).HasMaxLength(32);
        entity.Property(x => x.PolicyBinding).HasMaxLength(64);
        entity.Property(x => x.AssignedRequirements).HasDefaultValue(0);
        entity.Property(x => x.AcceptedRequirements).HasDefaultValue(0);
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasIndex(x => x.Code).IsUnique();
        entity.HasIndex(x => new { x.TenantId, x.RequestId }).IsUnique();
        entity.HasIndex(x => new { x.TenantId, x.ContractClauseId, x.ObligationId });

        entity.HasOne<ContractEntity>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ContractId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ContractClauseEntity>().WithMany()
            .HasForeignKey(x => new { x.ContractId, x.ContractClauseId })
            .HasPrincipalKey(x => new { x.ContractId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<ContractClauseObligationEntity>().WithMany()
            .HasForeignKey(x => new { x.ContractClauseId, x.ObligationId }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TenantMembershipEntity>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CustodianMembershipId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<TenantMembershipEntity>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ReviewerMembershipId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
