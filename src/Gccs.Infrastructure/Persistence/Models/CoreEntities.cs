using Gccs.Application.Identity;
using Gccs.Application.Labor;
using Gccs.Application.Reports;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;
using Gccs.Domain.Companies;
using Gccs.Domain.Compliance;
using Gccs.Domain.Common;
using Gccs.Domain.Contracts;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;

namespace Gccs.Infrastructure.Persistence.Models;

public abstract class AuditedEntity
{
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

public sealed class TenantEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public TenantStatus Status { get; set; }
    public TenantDataPosture DataPosture { get; set; }
    public DateOnly? TrialEndsAt { get; set; }

    public ICollection<UserEntity> Users { get; set; } = [];
    public ICollection<TenantMembershipEntity> Memberships { get; set; } = [];
    public ICollection<TenantInvitationEntity> Invitations { get; set; } = [];
    public ICollection<RoleEntity> Roles { get; set; } = [];
    public ICollection<TenantDataHandlingModeHistoryEntity> DataHandlingModeHistory { get; set; } = [];
    public PlatformTenantOnboardingEntity? PlatformOnboarding { get; set; }
    public TenantSubscriptionEntity? Subscription { get; set; }
}

public sealed class TenantSubscriptionEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public TenantKind TenantKind { get; set; }
    public SubscriptionPlan Plan { get; set; }
    public string PlanCode { get; set; } = string.Empty;
    public SubscriptionStatus Status { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public DateTimeOffset? GraceEndsAt { get; set; }
    public string? ExternalCustomerReference { get; set; }
    public string? ExternalSubscriptionReference { get; set; }
    public string StatusReason { get; set; } = string.Empty;
    public long Version { get; set; }

    public TenantEntity? Tenant { get; set; }
    public ICollection<TenantSubscriptionTransitionEntity> Transitions { get; set; } = [];
}

public sealed class TenantSubscriptionTransitionEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SubscriptionId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestFingerprint { get; set; } = string.Empty;
    public string Transition { get; set; } = string.Empty;
    public string ResultJson { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public Guid ActorUserId { get; set; }

    public TenantSubscriptionEntity? Subscription { get; set; }
}

public sealed class PlatformTenantOnboardingEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid InvitationId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestFingerprint { get; set; } = string.Empty;
    public TenantOnboardingType OnboardingType { get; set; }
    public TenantOnboardingStatus Status { get; set; }
    public string CustomerReference { get; set; } = string.Empty;
    public string OwnerEmail { get; set; } = string.Empty;
    public string OwnerDisplayName { get; set; } = string.Empty;
    public string? PlanCode { get; set; }
    public string? SubscriptionReference { get; set; }
    public bool CommercialApprovalConfirmed { get; set; }
    public string SetupReason { get; set; } = string.Empty;
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public string? CancellationReason { get; set; }

    public TenantEntity? Tenant { get; set; }
    public TenantInvitationEntity? Invitation { get; set; }
}

public sealed class TenantDataHandlingModeHistoryEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public TenantDataPosture? PreviousMode { get; set; }
    public TenantDataPosture NewMode { get; set; }
    public Guid ActorUserId { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? ApprovalRecordReference { get; set; }

    public TenantEntity? Tenant { get; set; }
}

public sealed class GovernmentCloudEnvironmentEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public EnvironmentDeploymentType EnvironmentType { get; set; }
    public string Region { get; set; } = string.Empty;
    public string Boundary { get; set; } = string.Empty;
    public string NetworkSegment { get; set; } = string.Empty;
    public string StorageAccount { get; set; } = string.Empty;
    public string DatabaseService { get; set; } = string.Empty;
    public string KeyManagementService { get; set; } = string.Empty;
    public string LoggingWorkspace { get; set; } = string.Empty;
    public string BackupPolicy { get; set; } = string.Empty;
    public bool PrivateNetworkingEnabled { get; set; }
    public bool StorageEncryptionEnabled { get; set; }
    public bool DatabaseEncryptionEnabled { get; set; }
    public bool CustomerManagedKeysEnabled { get; set; }
    public bool AuditLoggingEnabled { get; set; }
    public bool ImmutableLoggingEnabled { get; set; }
    public bool BackupEnabled { get; set; }
    public bool RestoreTested { get; set; }
    public EnvironmentReadinessStatus Status { get; set; }
    public string? ReviewerName { get; set; }
    public string? ReviewNotes { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public ICollection<GovernmentCloudEnvironmentStatusHistoryEntity> StatusHistory { get; set; } = [];
}

public sealed class GovernmentCloudEnvironmentStatusHistoryEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EnvironmentId { get; set; }
    public EnvironmentReadinessStatus? PreviousStatus { get; set; }
    public EnvironmentReadinessStatus NewStatus { get; set; }
    public string? ReviewerName { get; set; }
    public string? ReviewNotes { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public Guid ChangedByUserId { get; set; }
    public string HistoryNote { get; set; } = string.Empty;

    public TenantEntity? Tenant { get; set; }
    public GovernmentCloudEnvironmentEntity? Environment { get; set; }
}

public sealed class RegulatedTenantProvisioningRequestEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string TenantName { get; set; } = string.Empty;
    public string CustomerType { get; set; } = string.Empty;
    public Guid EnvironmentId { get; set; }
    public TenantDataPosture DataHandlingMode { get; set; }
    public bool CuiApprovalComplete { get; set; }
    public string KeyPolicy { get; set; } = string.Empty;
    public string SupportModel { get; set; } = string.Empty;
    public string MigrationSource { get; set; } = string.Empty;
    public RegulatedProvisioningStatus Status { get; set; }
    public Guid? ProvisionedTenantId { get; set; }
    public string? FailureReason { get; set; }
    public string? RollbackDecision { get; set; }
    public string? FailureOwner { get; set; }

    public TenantEntity? Tenant { get; set; }
    public GovernmentCloudEnvironmentEntity? Environment { get; set; }
    public ICollection<RegulatedProvisioningApprovalEntity> Approvals { get; set; } = [];
    public ICollection<RegulatedProvisioningChecklistEntity> Checklist { get; set; } = [];
}

public sealed class RegulatedProvisioningApprovalEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public RegulatedProvisioningApprovalArea Area { get; set; }
    public string ApproverName { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAt { get; set; }
    public Guid ApprovedByUserId { get; set; }

    public RegulatedTenantProvisioningRequestEntity? Request { get; set; }
}

public sealed class RegulatedProvisioningChecklistEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public RegulatedProvisioningChecklistItem Item { get; set; }
    public string CompletedByName { get; set; } = string.Empty;
    public string EvidenceReference { get; set; } = string.Empty;
    public DateTimeOffset CompletedAt { get; set; }
    public Guid CompletedByUserId { get; set; }

    public RegulatedTenantProvisioningRequestEntity? Request { get; set; }
}

public sealed class RegulatedTenantProvisioningHistoryEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public RegulatedProvisioningStatus? PreviousStatus { get; set; }
    public RegulatedProvisioningStatus NewStatus { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public Guid ChangedByUserId { get; set; }
    public string Note { get; set; } = string.Empty;

    public RegulatedTenantProvisioningRequestEntity? Request { get; set; }
}

public sealed class GovernmentCloudReleaseReadinessEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EnvironmentId { get; set; }
    public string Version { get; set; } = string.Empty;
    public string ReleaseWindow { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public GovernmentCloudReleaseStatus Status { get; set; }
    public string? ApproverName { get; set; }
    public string? ApprovalNotes { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? Result { get; set; }
    public string? RollbackStatus { get; set; }
    public DateTimeOffset? DeployedAt { get; set; }

    public GovernmentCloudEnvironmentEntity? Environment { get; set; }
    public ICollection<GovernmentCloudReleaseChecklistEntity> Checklist { get; set; } = [];
    public ICollection<GovernmentCloudReleaseEvidenceEntity> Evidence { get; set; } = [];
    public ICollection<GovernmentCloudReleaseGapEntity> Gaps { get; set; } = [];
}

public sealed class GovernmentCloudReleaseChecklistEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReadinessId { get; set; }
    public GovernmentCloudReleaseChecklistItem Item { get; set; }
    public string EvidenceReference { get; set; } = string.Empty;
    public DateTimeOffset CompletedAt { get; set; }
    public Guid CompletedByUserId { get; set; }

    public GovernmentCloudReleaseReadinessEntity? Readiness { get; set; }
}

public sealed class GovernmentCloudReleaseEvidenceEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReadinessId { get; set; }
    public GovernmentCloudReleaseEvidenceType EvidenceType { get; set; }
    public string Link { get; set; } = string.Empty;
    public DateTimeOffset LinkedAt { get; set; }
    public Guid LinkedByUserId { get; set; }

    public GovernmentCloudReleaseReadinessEntity? Readiness { get; set; }
}

public sealed class GovernmentCloudReleaseGapEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ReadinessId { get; set; }
    public GovernmentCloudReleaseGapArea Area { get; set; }
    public GovernmentCloudReleaseGapSeverity Severity { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsOpen { get; set; }

    public GovernmentCloudReleaseReadinessEntity? Readiness { get; set; }
}

public sealed class CuiReadyApprovalChecklistEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public int Version { get; set; }
    public CuiReadyChecklistState State { get; set; }
    public string? RejectionReason { get; set; }
    public string? ReviewNotes { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public ICollection<CuiReadyApprovalChecklistItemEntity> Items { get; set; } = [];
}

public sealed class CuiReadyApprovalChecklistItemEntity
{
    public Guid Id { get; set; }
    public Guid ChecklistId { get; set; }
    public string ItemKey { get; set; } = string.Empty;
    public string Section { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsRequired { get; set; }
    public CuiReadyChecklistItemStatus Status { get; set; }
    public string? Owner { get; set; }
    public string? EvidenceLink { get; set; }
    public Guid? ReviewerUserId { get; set; }
    public DateOnly? ReviewedAt { get; set; }
    public string? Notes { get; set; }
    public Guid? SupportingRecordId { get; set; }
    public string? SupportingVersion { get; set; }

    public CuiReadyApprovalChecklistEntity? Checklist { get; set; }
}

public sealed class SharedResponsibilityMatrixAcknowledgementEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string MatrixId { get; set; } = string.Empty;
    public string MatrixVersion { get; set; } = string.Empty;
    public string MatrixTitle { get; set; } = string.Empty;
    public Guid AcknowledgedByUserId { get; set; }
    public DateTimeOffset AcknowledgedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
}

public sealed class DataHandlingNoticeAcknowledgementEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public TenantDataPosture Mode { get; set; }
    public string WorkflowContext { get; set; } = string.Empty;
    public string NoticeId { get; set; } = string.Empty;
    public string NoticeVersion { get; set; } = string.Empty;
    public DateTimeOffset AcknowledgedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
}

public sealed class CuiSupportEscalationEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string SourceWorkflow { get; set; } = string.Empty;
    public string AffectedEntityType { get; set; } = string.Empty;
    public string AffectedEntityId { get; set; } = string.Empty;
    public CuiSupportEscalationCategory Category { get; set; }
    public CuiSupportEscalationSeverity Severity { get; set; }
    public CuiSupportEscalationStatus Status { get; set; }
    public string? Owner { get; set; }
    public string Description { get; set; } = string.Empty;
    public bool IsAffectedContentBlocked { get; set; }
    public string? StatusNote { get; set; }
    public DateTimeOffset? StatusChangedAt { get; set; }
    public Guid? StatusChangedByUserId { get; set; }
    public DateTimeOffset SlaDueAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public ICollection<CuiSupportEscalationResolutionEntity> Resolutions { get; set; } = [];
    public ICollection<CuiSupportEscalationEventEntity> Events { get; set; } = [];
}

public sealed class CuiSupportEscalationEventEntity
{
    public Guid Id { get; set; }
    public Guid EscalationId { get; set; }
    public CuiSupportEscalationStatus Status { get; set; }
    public string Note { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public Guid ActorUserId { get; set; }
    public CuiSupportEscalationEntity? Escalation { get; set; }
}

public sealed class CuiSupportEscalationResolutionEntity
{
    public Guid Id { get; set; }
    public Guid EscalationId { get; set; }
    public CuiSupportEscalationResolutionType ResolutionType { get; set; }
    public string Summary { get; set; } = string.Empty;
    public DateTimeOffset ResolvedAt { get; set; }
    public Guid ResolvedByUserId { get; set; }

    public CuiSupportEscalationEntity? Escalation { get; set; }
}

public sealed class UserEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? PreferredTenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public UserStatus Status { get; set; }
    public bool MfaEnabled { get; set; }
    public DateTimeOffset? LastSignedInAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public TenantEntity? PreferredTenant { get; set; }
    public ICollection<UserRoleEntity> UserRoles { get; set; } = [];
    public ICollection<TenantMembershipEntity> Memberships { get; set; } = [];
}

public sealed class TenantMembershipEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public MembershipStatus Status { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public DateTimeOffset? LastAccessedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public UserEntity? User { get; set; }
}

public sealed class TenantInvitationEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public string? InvitationTokenHash { get; set; }
    public TenantInvitationStatus Status { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public Guid? AcceptedByUserId { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public DateTimeOffset? NotificationSentAt { get; set; }
    public string NotificationPlaceholder { get; set; } = string.Empty;
    public InvitationDeliveryStatus DeliveryStatus { get; set; }
    public int DeliveryAttemptCount { get; set; }
    public DateTimeOffset? NextDeliveryAttemptAt { get; set; }
    public DateTimeOffset? DeliveryLeaseUntil { get; set; }
    public DateTimeOffset? LastDeliveryAttemptAt { get; set; }
    public string? DeliveryProviderMessageId { get; set; }
    public string? DeliveryFailureCode { get; set; }

    public TenantEntity? Tenant { get; set; }
}

public sealed class SamlIdentityProviderConfigurationEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string EntityId { get; set; } = string.Empty;
    public string SsoUrl { get; set; } = string.Empty;
    public string? CertificatePem { get; set; }
    public string? CertificateFingerprint { get; set; }
    public DateTimeOffset CertificateExpiresAt { get; set; }
    public SamlSigningRequirement SigningRequirement { get; set; }
    public SamlNameIdFormat NameIdFormat { get; set; }
    public string AttributeMappingsJson { get; set; } = "{}";
    public SamlConfigurationStatus Status { get; set; }
    public string? MetadataUrl { get; set; }
    public string CallbackUrl { get; set; } = string.Empty;
    public DateTimeOffset? LastTestedAt { get; set; }
    public SamlTestResult? LastTestResult { get; set; }
    public string? LastTestDiagnosticSummary { get; set; }

    public TenantEntity? Tenant { get; set; }
}

public sealed class TenantSsoPolicyEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public SsoEnforcementMode Mode { get; set; }
    public Guid? SamlConfigurationId { get; set; }
    public string? RequiredEmailDomain { get; set; }
    public string RequiredAttributesJson { get; set; } = "{}";

    public TenantEntity? Tenant { get; set; }
}

public sealed class SamlAccountLinkEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid MembershipId { get; set; }
    public Guid UserId { get; set; }
    public string SamlSubject { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public Guid? SamlConfigurationId { get; set; }
    public string AttributesJson { get; set; } = "{}";
    public DateTimeOffset? LastSuccessfulSignInAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public TenantMembershipEntity? Membership { get; set; }
    public UserEntity? User { get; set; }
}

public sealed class BreakGlassAccessGrantEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid ApprovedByUserId { get; set; }
    public string ApprovalReference { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public BreakGlassGrantStatus Status { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public Guid? LastUsedByUserId { get; set; }

    public TenantEntity? Tenant { get; set; }
    public UserEntity? User { get; set; }
}

public sealed class ScimProvisioningConfigurationEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public bool Enabled { get; set; }
    public string? TokenHash { get; set; }
    public string? EndpointLabel { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public DateTimeOffset? TokenRotatedAt { get; set; }
    public DateTimeOffset? TokenRevokedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
}

public sealed class ScimGroupMappingEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string GroupDisplayName { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;

    public TenantEntity? Tenant { get; set; }
}

public sealed class ScimProvisionedIdentityEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string ExternalId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public Guid MembershipId { get; set; }
    public DateTimeOffset? LastProvisionedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public UserEntity? User { get; set; }
    public TenantMembershipEntity? Membership { get; set; }
}

public sealed class NoCuiAcknowledgementEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string NoticeVersion { get; set; } = string.Empty;
    public string NoticeCopy { get; set; } = string.Empty;
    public DateTimeOffset AcknowledgedAt { get; set; }
}

public sealed class NotificationPreferenceEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public bool AssignmentNotificationsEnabled { get; set; }
    public bool DueSoonNotificationsEnabled { get; set; }
    public bool OverdueNotificationsEnabled { get; set; }
    public bool EvidenceRequestNotificationsEnabled { get; set; }
    public bool CertificationRenewalNotificationsEnabled { get; set; }
    public bool CmmcAffirmationNotificationsEnabled { get; set; }
}

public sealed class NotificationDeliveryEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public Guid SourceTaskId { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public string LinkUrl { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Placeholder { get; set; } = string.Empty;
    public string? FailureMessage { get; set; }
    public DateTimeOffset AttemptedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class AssignmentEmailDeliveryEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid NotificationDeliveryId { get; set; }
    public Guid UserId { get; set; }
    public string RecipientEmail { get; set; } = string.Empty;
    public string RecipientDisplayName { get; set; } = string.Empty;
    public string LinkUrl { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? ProviderMessageId { get; set; }
    public string? FailureCode { get; set; }
}

public sealed class RoleEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;

    public TenantEntity? Tenant { get; set; }
    public ICollection<UserRoleEntity> UserRoles { get; set; } = [];
    public ICollection<RolePermissionEntity> Permissions { get; set; } = [];
}

public sealed class UserRoleEntity
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }

    public UserEntity? User { get; set; }
    public RoleEntity? Role { get; set; }
}

public sealed class RolePermissionEntity
{
    public Guid RoleId { get; set; }
    public Permission Permission { get; set; }

    public RoleEntity? Role { get; set; }
}

public sealed class CompanyProfileEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string LegalEntityName { get; set; } = string.Empty;
    public string? DoingBusinessAs { get; set; }
    public string? Uei { get; set; }
    public string? CageCode { get; set; }
    public DateOnly? SamRegistrationExpiresAt { get; set; }
    public ContractorRole ContractorRole { get; set; }
    public string ProductsAndServices { get; set; } = string.Empty;
    public CompanyRange EmployeeRange { get; set; }
    public CompanyRange RevenueRange { get; set; }
    public string ItEnvironmentDescription { get; set; } = string.Empty;
    public bool UsesExternalServiceProvider { get; set; }
    public string? ExternalServiceProviderName { get; set; }
    public string KeySystemsJson { get; set; } = "[]";
    public string AgencyCustomersJson { get; set; } = "[]";
    public DataHandlingPosture DataHandlingPosture { get; set; }

    public TenantEntity? Tenant { get; set; }
    public ICollection<CompanyNaicsCodeEntity> NaicsCodes { get; set; } = [];
    public ICollection<CompanyCertificationEntity> Certifications { get; set; } = [];
    public ICollection<CompanyLocationEntity> Locations { get; set; } = [];
}

public sealed class CompanyNaicsCodeEntity
{
    public Guid Id { get; set; }
    public Guid CompanyProfileId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public string? SizeStandard { get; set; }
    public bool? QualifiesAsSmall { get; set; }
    public DateOnly? LastCheckedAt { get; set; }

    public CompanyProfileEntity? CompanyProfile { get; set; }
}

public sealed class CompanyCertificationEntity
{
    public Guid Id { get; set; }
    public Guid CompanyProfileId { get; set; }
    public CertificationType Type { get; set; }
    public CertificationStatus Status { get; set; }
    public string Issuer { get; set; } = string.Empty;
    public DateOnly? EffectiveAt { get; set; }
    public DateOnly? ExpiresAt { get; set; }
    public string? ReferenceNumber { get; set; }

    public CompanyProfileEntity? CompanyProfile { get; set; }
}

public sealed class CompanyLocationEntity
{
    public Guid Id { get; set; }
    public Guid CompanyProfileId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Street1 { get; set; } = string.Empty;
    public string? Street2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string StateOrProvince { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public bool IsPlaceOfPerformance { get; set; }

    public CompanyProfileEntity? CompanyProfile { get; set; }
}

public sealed class AuditLogEntryEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? ActorUserId { get; set; }
    public AuditAction Action { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? Classification { get; set; }
    public string? Mode { get; set; }
    public string Result { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public string IpAddress { get; set; } = string.Empty;
    public string UserAgent { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string MetadataJson { get; set; } = "{}";
}

public sealed class ComplianceTaskEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public ComplianceTaskType Type { get; set; }
    public ComplianceTaskStatus Status { get; set; }
    public RiskLevel RiskLevel { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public string OwnerFunction { get; set; } = string.Empty;
    public DateOnly? DueAt { get; set; }
    public Guid? ContractId { get; set; }
    public string? ObligationId { get; set; }
    public string? ControlId { get; set; }
    public Guid? EvidenceItemId { get; set; }
}

public sealed class ContractEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string ContractNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string AgencyOrPrimeName { get; set; } = string.Empty;
    public ContractorRelationship Relationship { get; set; }
    public ContractKind Kind { get; set; }
    public ContractStatus Status { get; set; }
    public DateOnly? AwardedAt { get; set; }
    public DateOnly PeriodOfPerformanceStart { get; set; }
    public DateOnly PeriodOfPerformanceEnd { get; set; }
    public string PlaceOfPerformance { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DataHandlingPosture DataHandlingPosture { get; set; }

    public ICollection<ContractDocumentEntity> Documents { get; set; } = [];
    public ICollection<ContractClauseEntity> Clauses { get; set; } = [];
    public ICollection<ContractDeliverableEntity> Deliverables { get; set; } = [];
    public ICollection<ContractReportingDeadlineEntity> ReportingDeadlines { get; set; } = [];
    public ICollection<EsrsApplicabilityEntity> EsrsApplicabilities { get; set; } = [];
    public ICollection<LaborApplicabilityEntity> LaborApplicabilities { get; set; } = [];
    public ICollection<SubcontractingReportDataRowEntity> SubcontractingReportDataRows { get; set; } = [];
    public ICollection<ContractSubcontractorEntity> Subcontractors { get; set; } = [];
}

public sealed class EsrsApplicabilityEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ContractId { get; set; }
    public Guid TaskId { get; set; }
    public string ContractType { get; set; } = string.Empty;
    public string Agency { get; set; } = string.Empty;
    public string SubcontractingPlanType { get; set; } = string.Empty;
    public string PrimeOrLowerTierRole { get; set; } = string.Empty;
    public EsrsReportType ReportType { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public DateOnly DueDate { get; set; }
    public string? SourceClause { get; set; }
    public string? Rationale { get; set; }
    public string OwnerFunction { get; set; } = string.Empty;
    public Guid? AssignedToUserId { get; set; }
    public Guid ReviewedByUserId { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }

    public ContractEntity? Contract { get; set; }
    public ComplianceTaskEntity? Task { get; set; }
}

public sealed class LaborApplicabilityEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ContractId { get; set; }
    public Guid? TaskId { get; set; }
    public bool ScaApplicable { get; set; }
    public bool DbaApplicable { get; set; }
    public string? OtherFarPart22Obligations { get; set; }
    public string PlaceOfPerformance { get; set; } = string.Empty;
    public DateOnly ContractPeriodStart { get; set; }
    public DateOnly ContractPeriodEnd { get; set; }
    public string? WageDeterminationReference { get; set; }
    public Guid? WageDeterminationEvidenceItemId { get; set; }
    public Guid? SourceContractClauseId { get; set; }
    public string? SourceClause { get; set; }
    public string? Rationale { get; set; }
    public string OwnerFunction { get; set; } = string.Empty;
    public LaborApplicabilityStatus Status { get; set; }
    public LaborApplicabilityReviewStatus ReviewStatus { get; set; }
    public string? ReviewNotes { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }

    public ContractEntity? Contract { get; set; }
    public ContractClauseEntity? SourceContractClause { get; set; }
    public ComplianceTaskEntity? Task { get; set; }
    public EvidenceItemEntity? WageDeterminationEvidenceItem { get; set; }
}

public sealed class SolicitationEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string SolicitationNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Agency { get; set; } = string.Empty;
    public DateOnly? ResponseDueAt { get; set; }
    public ContractKind ExpectedContractKind { get; set; }
    public string SetAside { get; set; } = string.Empty;
}

public sealed class ContractDocumentEntity : IClassifiedContentEntity, IContainableContentEntity
{
    public Guid? ObjectWriteIntentId { get; set; }
    public Guid? ObjectWriteIntentTenantId { get; set; }
    public long ClassificationRevision { get; set; }
    public Guid Id { get; set; }
    public Guid ContractId { get; set; }
    public ContractDocumentType Type { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string? StorageUri { get; set; }
    public string? ExtractedTextHash { get; set; }
    public string ValidationStatus { get; set; } = string.Empty;
    public string MalwareScanStatus { get; set; } = string.Empty;
    public string NoticeVersion { get; set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; set; }
    public Guid UploadedByUserId { get; set; }
    public bool ContainsPotentialCui { get; set; }
    public ContentClassification Classification { get; set; } = ContentClassification.Unclassified;
    public ContentClassificationSource ClassificationSource { get; set; } = ContentClassificationSource.UserSelected;
    public decimal? ClassificationConfidence { get; set; }
    public Guid? ClassificationReviewedByUserId { get; set; }
    public DateTimeOffset? ClassificationReviewedAt { get; set; }
    public string? ClassificationReason { get; set; }
    public bool ClassificationIsApprovedDemoContent { get; set; }
    public bool IsUseBlocked { get; set; }
    public DateTimeOffset? UseBlockedAt { get; set; }

    public ContractEntity? Contract { get; set; }
    public ICollection<ExtractionJobEntity> ExtractionJobs { get; set; } = [];
}

public sealed class ExtractionJobEntity : IClassifiedContentEntity, IContainableContentEntity
{
    public long ClassificationRevision { get; set; }
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SourceDocumentId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public ExtractionJobStatus Status { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? FailureReason { get; set; }
    public Guid? ProcessingLeaseId { get; set; }
    public DateTimeOffset? ProcessingLeaseUntil { get; set; }
    public int ProcessingAttemptCount { get; set; }
    public DateTimeOffset? LastProcessingAttemptAt { get; set; }
    public ContentClassification Classification { get; set; } = ContentClassification.Unclassified;
    public ContentClassificationSource ClassificationSource { get; set; } = ContentClassificationSource.SystemSuggested;
    public decimal? ClassificationConfidence { get; set; }
    public Guid? ClassificationReviewedByUserId { get; set; }
    public DateTimeOffset? ClassificationReviewedAt { get; set; }
    public string? ClassificationReason { get; set; }
    public bool ClassificationIsApprovedDemoContent { get; set; }
    public bool IsUseBlocked { get; set; }
    public DateTimeOffset? UseBlockedAt { get; set; }

    public TenantEntity? Tenant { get; set; }
    public ContractDocumentEntity? SourceDocument { get; set; }
    public ICollection<ClauseCandidateEntity> Candidates { get; set; } = [];
}

public sealed class ClauseCandidateEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ExtractionJobId { get; set; }
    public Guid SourceDocumentId { get; set; }
    public string NormalizedCitation { get; set; } = string.Empty;
    public string RawExtractedText { get; set; } = string.Empty;
    public string? DetectedTitle { get; set; }
    public decimal Confidence { get; set; }
    public string LocationMetadata { get; set; } = string.Empty;
    public string MatchMethod { get; set; } = string.Empty;
    public string? ClauseLibraryId { get; set; }
    public string ReviewStatus { get; set; } = string.Empty;
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? DecisionNote { get; set; }
    public string? DecisionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public NpgsqlTypes.NpgsqlTsVector SearchVector { get; set; } = null!;

    public ExtractionJobEntity? ExtractionJob { get; set; }
    public ContractDocumentEntity? SourceDocument { get; set; }
}

public sealed class ContractClauseEntity : AuditedEntity
{
    public Guid Id { get; set; }
    public Guid ContractId { get; set; }
    public string ClauseLibraryId { get; set; } = string.Empty;
    public string ClauseNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Alternate { get; set; }
    public string? FullText { get; set; }
    public ClauseSource Source { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
    public string? SourceHash { get; set; }
    public string AttachmentReason { get; set; } = string.Empty;
    public string? SourceDocumentReference { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedByUserId { get; set; }
    public string? RemovalReason { get; set; }
    public bool RequiresFlowDown { get; set; }
    public DateOnly LastReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateOnly? NextReviewDueAt { get; set; }
    public string Confidence { get; set; } = "unknown";
    public bool RequiresExpertReview { get; set; }
    public ReviewState ReviewState { get; set; } = ReviewState.Draft;

    public ContractEntity? Contract { get; set; }
    public ICollection<ContractClauseObligationEntity> Obligations { get; set; } = [];
}

public sealed class ContractClauseObligationEntity
{
    public Guid ContractClauseId { get; set; }
    public string ObligationId { get; set; } = string.Empty;

    public ContractClauseEntity? ContractClause { get; set; }
    public ObligationEntity? Obligation { get; set; }
    public ICollection<ObligationApplicabilityEvaluationEntity> ApplicabilityEvaluations { get; set; } = [];
}

public sealed class ObligationApplicabilityEvaluationEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ContractClauseId { get; set; }
    public string ObligationId { get; set; } = string.Empty;
    public Guid? PreviousEvaluationId { get; set; }
    public string SourceRuleId { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public string FactsUsedJson { get; set; } = "[]";
    public string MissingFactsJson { get; set; } = "[]";
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset EvaluatedAt { get; set; }
    public Guid EvaluatedByUserId { get; set; }

    public ContractClauseObligationEntity? ContractClauseObligation { get; set; }
    public ObligationApplicabilityEvaluationEntity? PreviousEvaluation { get; set; }
}

public sealed class ContractDeliverableEntity
{
    public Guid Id { get; set; }
    public Guid ContractId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateOnly? DueAt { get; set; }
    public string OwnerFunction { get; set; } = string.Empty;
    public DeliverableStatus Status { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public Guid? CalendarReminderTaskId { get; set; }

    public ContractEntity? Contract { get; set; }
}

public sealed class ContractSizeCheckEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ContractId { get; set; }
    public string NaicsCode { get; set; } = string.Empty;
    public string Result { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public decimal? Threshold { get; set; }
    public string? Unit { get; set; }
    public decimal? EnteredValue { get; set; }
    public string MissingInformationJson { get; set; } = "[]";
    public string? SourceUrl { get; set; }
    public DateOnly? SourceEffectiveAt { get; set; }
    public DateOnly? SourceLastReviewedAt { get; set; }
    public Guid? ExpertReviewTaskId { get; set; }
    public DateTimeOffset RunAt { get; set; }
    public Guid RunByUserId { get; set; }

    public ContractEntity? Contract { get; set; }
    public ComplianceTaskEntity? ExpertReviewTask { get; set; }
}

public sealed class ContractReportingDeadlineEntity
{
    public Guid Id { get; set; }
    public Guid ContractId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateOnly DueAt { get; set; }
    public RecurrencePattern Recurrence { get; set; }
    public string OwnerFunction { get; set; } = string.Empty;
    public string SourceClauseNumbersJson { get; set; } = "[]";

    public ContractEntity? Contract { get; set; }
}
