import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const {
  acknowledgeNoCuiNoticeMock,
  acknowledgeSharedResponsibilityMatrixMock,
  acceptClauseCandidateMock,
  editClauseCandidateMock,
  archiveReportMock,
  allWorkflowAccess,
  approveCuiReadyApprovalChecklistMock,
  assignContractObligationOwnerMock,
  attachContractClauseMock,
  clauseLibraryItem,
  contract,
  contractClause,
  contractDeliverable,
  contractDocument,
  createCmmcAssessmentMock,
  createCmmcPoamItemMock,
  createSprsScoreCalculationMock,
  createSubcontractorEvidenceRequestMock,
  createSubcontractorFlowDownMock,
  createSubcontractorMock,
  createContractDeliverableMock,
  createContractMock,
  createContractDocumentMock,
  createCuiReadyApprovalChecklistMock,
  createEvidenceMetadataMock,
  createEvidenceUploadIntentMock,
  createTenantInvitationMock,
  deleteContractDocumentMock,
  fallbackOverview,
  getCompanyProfileMock,
  getCmmcAssessmentsMock,
  getCmmcControlLibraryMock,
  getCmmcControlStatusesMock,
  getCmmcPoamItemsMock,
  getSprsScoringRuleSetsMock,
  getSprsScoreCalculationsMock,
  getSubcontractorsMock,
  getSubcontractorEvidenceRequestsMock,
  getSubcontractorFlowDownsMock,
  getApprovedEvidencePackagesMock,
  getCalendarEventsMock,
  getContractClausesMock,
  getContractDeliverablesMock,
  getContractDocumentExtractionResultsMock,
  getContractDocumentsMock,
  getContractObligationDetailMock,
  getContractObligationsMock,
  getContractsMock,
  getContentClassificationReviewItemsMock,
  getCuiReadyApprovalChecklistsMock,
  getEvidenceItemsMock,
  getEvidencePackageMock,
  getRecentReportsMock,
  getReportArtifactMock,
  getReportExportMock,
  getAuditLogEntityTypesMock,
  getAuditLogsMock,
  exportCuiAuditLogsMock,
  getNoCuiAcknowledgementStatusMock,
  getNotificationPreferencesMock,
  getNotificationsMock,
  getObligationAssignmentCandidatesMock,
  getPublishedSharedResponsibilityMatrixMock,
  getPortalPackageActivityReportMock,
  getSharedPortalPackagesMock,
  getSharedResponsibilityMatrixAcknowledgementsMock,
  getComplianceOverviewMock,
  getCurrentUserAccessMock,
  getDevelopmentTestingContextMock,
  getMyTenantWorkspacesMock,
  getSelectedDevelopmentRoleMock,
  getSelectedDevelopmentUserIdMock,
  getSelectedTenantIdMock,
  getTenantMock,
  getTenantDataHandlingModeHistoryMock,
  getTenantInvitationsMock,
  getTenantMembersMock,
  invitations,
  calendarEvents,
  cmmcAssessment,
  cmmcControl,
  cmmcPoamItem,
  subcontractor,
  evidenceMetadata,
  members,
  notification,
  obligationDashboardItem,
  obligationDetail,
  overview,
  profile,
  restrictedAccess,
  markClauseCandidateNeedsClarificationMock,
  markNotificationReadMock,
  runDueDateRemindersMock,
  revokeTenantInvitationMock,
  generateCmmcReadinessReportMock,
  generateSprsReadinessReportMock,
  generateComplianceStatusReportMock,
  generateContractClauseObligationsMock,
  generateEvidencePackageMock,
  generateSubcontractorComplianceReportMock,
  removeContractClauseMock,
  rejectClauseCandidateMock,
  rejectCuiReadyApprovalChecklistMock,
  restoreReportMock,
  requestReportPdfExportMock,
  downloadReportExportMock,
  reclassifyEvidenceItemMock,
  saveCompanyProfileMock,
  searchClauseLibraryMock,
  selectDevelopmentTestingContextMock,
  selectMyTenantWorkspaceMock,
  selectTenantMock,
  startContractDocumentExtractionMock,
  supersedeClauseCandidateMock,
  supersedeCuiReadyApprovalChecklistMock,
  submitCuiReadyApprovalChecklistMock,
  updateCuiReadyApprovalChecklistItemMock,
  updateCmmcAssessmentMock,
  updateContractDeliverableMock,
  updateContractObligationStatusMock,
  updateContractMock,
  updateEvidenceMetadataMock,
  updateNotificationPreferencesMock,
  updateTenantDataHandlingModeMock,
  updateTenantMemberStatusMock,updateSubcontractorFlowDownMock
} = vi.hoisted(() => ({
  acknowledgeNoCuiNoticeMock: vi.fn(),
  acknowledgeSharedResponsibilityMatrixMock: vi.fn(),
  acceptClauseCandidateMock: vi.fn(),
  editClauseCandidateMock: vi.fn(),
  archiveReportMock: vi.fn(),
  approveCuiReadyApprovalChecklistMock: vi.fn(),
  assignContractObligationOwnerMock: vi.fn(),
  attachContractClauseMock: vi.fn(),
  createContractDeliverableMock: vi.fn(),
  createCmmcAssessmentMock: vi.fn(),
  createCmmcPoamItemMock: vi.fn(),
  createSprsScoreCalculationMock: vi.fn(),
  createSubcontractorEvidenceRequestMock: vi.fn(),
  createSubcontractorFlowDownMock: vi.fn(),
  createSubcontractorMock: vi.fn(),
  createContractMock: vi.fn(),
  createContractDocumentMock: vi.fn(),
  createCuiReadyApprovalChecklistMock: vi.fn(),
  createEvidenceMetadataMock: vi.fn(),
  createEvidenceUploadIntentMock: vi.fn(),
  createTenantInvitationMock: vi.fn(),
  deleteContractDocumentMock: vi.fn(),
  getAuditLogEntityTypesMock: vi.fn(),
  getAuditLogsMock: vi.fn(),
  exportCuiAuditLogsMock: vi.fn(),
  getCalendarEventsMock: vi.fn(),
  getCmmcAssessmentsMock: vi.fn(),
  getCmmcControlLibraryMock: vi.fn(),
  getCmmcControlStatusesMock: vi.fn(),
  getCmmcPoamItemsMock: vi.fn(),
  getSprsScoringRuleSetsMock: vi.fn(),
  getSprsScoreCalculationsMock: vi.fn(),
  getSubcontractorsMock: vi.fn(),
  getSubcontractorEvidenceRequestsMock: vi.fn(),
  getSubcontractorFlowDownsMock: vi.fn(),
  getApprovedEvidencePackagesMock: vi.fn(),
  getCompanyProfileMock: vi.fn(),
  getContractClausesMock: vi.fn(),
  getContractDeliverablesMock: vi.fn(),
  getContractDocumentExtractionResultsMock: vi.fn(),
  getContractDocumentsMock: vi.fn(),
  getContractObligationDetailMock: vi.fn(),
  getContractObligationsMock: vi.fn(),
  getContractsMock: vi.fn(),
  getContentClassificationReviewItemsMock: vi.fn(),
  getCuiReadyApprovalChecklistsMock: vi.fn(),
  getEvidenceItemsMock: vi.fn(),
  getEvidencePackageMock: vi.fn(),
  getRecentReportsMock: vi.fn(),
  getReportArtifactMock: vi.fn(),
  getReportExportMock: vi.fn(),
  getComplianceOverviewMock: vi.fn(),
  getCurrentUserAccessMock: vi.fn(),
  getDevelopmentTestingContextMock: vi.fn(),
  getMyTenantWorkspacesMock: vi.fn(),
  getSelectedDevelopmentRoleMock: vi.fn(),
  getSelectedDevelopmentUserIdMock: vi.fn(),
  getSelectedTenantIdMock: vi.fn(),
  getTenantMock: vi.fn(),
  getTenantDataHandlingModeHistoryMock: vi.fn(),
  getNoCuiAcknowledgementStatusMock: vi.fn(),
  getNotificationPreferencesMock: vi.fn(),
  getNotificationsMock: vi.fn(),
  getObligationAssignmentCandidatesMock: vi.fn(),
  getPublishedSharedResponsibilityMatrixMock: vi.fn(),
  getPortalPackageActivityReportMock: vi.fn(),
  getSharedPortalPackagesMock: vi.fn(),
  getSharedResponsibilityMatrixAcknowledgementsMock: vi.fn(),
  generateCmmcReadinessReportMock: vi.fn(),
  generateSprsReadinessReportMock: vi.fn(),
  generateComplianceStatusReportMock: vi.fn(),
  generateContractClauseObligationsMock: vi.fn(),
  generateEvidencePackageMock: vi.fn(),
  generateSubcontractorComplianceReportMock: vi.fn(),
  getTenantInvitationsMock: vi.fn(),
  getTenantMembersMock: vi.fn(),
  markClauseCandidateNeedsClarificationMock: vi.fn(),
  markNotificationReadMock: vi.fn(),
  runDueDateRemindersMock: vi.fn(),
  revokeTenantInvitationMock: vi.fn(),
  removeContractClauseMock: vi.fn(),
  rejectClauseCandidateMock: vi.fn(),
  rejectCuiReadyApprovalChecklistMock: vi.fn(),
  restoreReportMock: vi.fn(),
  requestReportPdfExportMock: vi.fn(),
  downloadReportExportMock: vi.fn(),
  reclassifyEvidenceItemMock: vi.fn(),
  saveCompanyProfileMock: vi.fn(),
  searchClauseLibraryMock: vi.fn(),
  selectDevelopmentTestingContextMock: vi.fn(),
  selectMyTenantWorkspaceMock: vi.fn(),
  selectTenantMock: vi.fn(),
  startContractDocumentExtractionMock: vi.fn(),
  supersedeClauseCandidateMock: vi.fn(),
  supersedeCuiReadyApprovalChecklistMock: vi.fn(),
  submitCuiReadyApprovalChecklistMock: vi.fn(),
  updateCuiReadyApprovalChecklistItemMock: vi.fn(),
  updateCmmcAssessmentMock: vi.fn(),
  updateContractDeliverableMock: vi.fn(),
  updateContractObligationStatusMock: vi.fn(),
  updateContractMock: vi.fn(),
  updateEvidenceMetadataMock: vi.fn(),
  updateNotificationPreferencesMock: vi.fn(),
  updateTenantDataHandlingModeMock: vi.fn(),
  updateTenantMemberStatusMock: vi.fn(),
  updateSubcontractorFlowDownMock: vi.fn(),
  allWorkflowAccess: {
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
    userEmail: "admin@example.com",
    roles: ["Admin"],
    permissions: [
      "ManageUsers",
      "ManageCompanyProfile",
      "ManageContracts",
      "ManageObligations",
      "ViewCompanyProfile",
      "ViewContracts",
      "ViewObligations",
      "ReviewClauses",
      "ViewTasks",
      "ViewEvidence",
      "ManageEvidence",
      "ApproveEvidence",
      "ViewCmmc",
      "ManageCmmc",
      "ViewSubcontractors",
      "ManageSubcontractors",
      "ViewReports",
      "ManageReports",
      "ArchiveReports",
      "ViewAuditLog"
    ],
    rolePermissionMatrix: {}
  },
  restrictedAccess: {
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    userId: "cccccccc-cccc-cccc-cccc-ccccccccccc2",
    userEmail: "auditor@example.com",
    roles: ["Auditor"],
    permissions: ["ViewObligations", "ViewReports"],
    rolePermissionMatrix: {}
  },
  fallbackOverview: {
    productPromise:
      "Connect to the FeDril API to load source-backed modules, obligations, review metadata, and tenant-scoped compliance workflow state.",
    mvpDataPosture: "No-CUI / compliance management only",
    readinessScore: {
      score: null,
      controlsTotal: 0,
      controlsApplicable: 0,
      controlsImplemented: 0,
      controlsNotApplicable: 0,
      status: "Not started"
    },
    contractRiskIndicator: {
      level: "Low",
      activeContracts: 0,
      highRiskObligations: 0,
      overduePoams: 0,
      openPoams: 0,
      missingEvidenceControls: 0,
      openHighRiskTasks: 0,
      overdueHighRiskTasks: 0
    },
    modules: [],
    priorityObligations: [],
    alerts: []
  },
  invitations: [
    {
      invitationId: "dddddddd-dddd-dddd-dddd-ddddddddddd1",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      email: "pending@example.com",
      roleName: "Contributor",
      invitationToken: "pending-token",
      status: "Pending",
      expiresAt: "2026-06-20T12:00:00Z",
      acceptedAt: null,
      acceptedByUserId: null,
      revokedAt: null,
      revokedByUserId: null,
      notificationSentAt: "2026-06-13T12:00:00Z",
      notificationPlaceholder: "Local invitation notification queued for pending@example.com with token pending-token.",
      createdAt: "2026-06-13T12:00:00Z",
      updatedAt: null
    }
  ],
  members: [
    {
      membershipId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      email: "admin@example.com",
      displayName: "Avery Admin",
      userStatus: "Active",
      membershipStatus: "Active",
      roleName: "Admin",
      mfaEnabled: true,
      lastSignedInAt: null,
      lastAccessedAt: null,
      createdAt: "2026-06-13T12:00:00Z",
      updatedAt: null
    }
  ],
  notification: {
    id: "16131613-1613-1613-1613-161316131631",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
    sourceTaskId: "16131613-1613-1613-1613-161316131632",
    sourceType: "ComplianceTask",
    linkUrl: "/tasks/16131613-1613-1613-1613-161316131632",
    category: "assignment",
    status: "Delivered",
    placeholder: "Task 'Assigned notification task' was assigned to you.",
    attemptedAt: "2026-06-15T14:00:00Z",
    readAt: null
  },
  overview: {
    productPromise: "Keep every govcon obligation tied to evidence and review status.",
    mvpDataPosture: "No-CUI / compliance management only",
    readinessScore: {
      score: 72,
      controlsTotal: 25,
      controlsApplicable: 25,
      controlsImplemented: 18,
      controlsNotApplicable: 0,
      status: "Moderate coverage"
    },
    contractRiskIndicator: {
      level: "High",
      activeContracts: 2,
      highRiskObligations: 4,
      overduePoams: 1,
      openPoams: 3,
      missingEvidenceControls: 5,
      openHighRiskTasks: 2,
      overdueHighRiskTasks: 1
    },
    modules: [
      {
        key: "company-profile",
        name: "Company compliance profile",
        purpose: "Capture entity, SAM, NAICS, certification, and data posture details.",
        status: "planned"
      },
      {
        key: "obligations",
        name: "Obligation dashboard",
        purpose: "Map clauses to actions, owners, evidence, deadlines, and source links.",
        status: "seeded"
      }
    ],
    priorityObligations: [
      {
        id: "far-52-204-21",
        source: "FAR 52.204-21",
        title: "Basic Safeguarding of Covered Contractor Information Systems",
        ownerFunction: "IT/security",
        riskLevel: "High",
        sourceUrl: "https://www.acquisition.gov/far/52.204-21",
        lastReviewedAt: "2026-06-03"
      }
    ],
    alerts: [
      {
        alertType: "overdue_poam",
        severity: "High",
        title: "Overdue POA&M",
        message: "POA&M for AC.L1-3.1.1 is overdue: missing access review evidence.",
        entityType: "PoamItem",
        entityId: "abababab-abab-abab-abab-abababababab",
        detectedUtc: "2026-06-20T12:00:00Z"
      }
    ]
  },
  profile: {
    id: "99999999-9999-9999-9999-999999999991",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    legalEntityName: "Acme Federal Services",
    doingBusinessAs: "Acme Gov",
    uei: "ABCDEF123456",
    cageCode: "1A2B3",
    samRegistrationExpiresAt: "2027-06-15",
    naicsCodes: [
      {
        code: "541330",
        title: "Engineering Services",
        isPrimary: true,
        sizeStandard: "$25.5M",
        qualifiesAsSmall: true,
        lastCheckedAt: "2026-06-15"
      }
    ],
    certifications: [],
    agencyCustomers: ["Department of Defense"],
    contractorRole: "Subcontractor",
    productsAndServices: "Engineering and cybersecurity support services",
    employeeRange: "Small",
    revenueRange: "Small",
    locations: [
      {
        name: "HQ",
        street1: "100 Main St",
        street2: null,
        city: "Arlington",
        stateOrProvince: "VA",
        postalCode: "22201",
        country: "USA",
        isPlaceOfPerformance: true
      }
    ],
    itEnvironment: {
      description: "Microsoft 365 GCC High with managed endpoints.",
      usesExternalServiceProvider: true,
      externalServiceProviderName: "Trusted MSP",
      keySystems: ["Microsoft 365", "Intune"]
    },
    dataHandlingPosture: "FciOnly",
    completionPercentage: 100,
    isComplete: true,
    validationErrors: {},
    createdAt: "2026-06-15T12:00:00Z",
    updatedAt: null
  },
  contract: {
    id: "88888888-8888-8888-8888-888888888881",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    contractNumber: "W15QKN-26-C-0001",
    title: "Base operations support services",
    agencyOrPrimeName: "Department of Defense",
    relationship: "Subcontractor",
    kind: "FixedPrice",
    status: "Active",
    awardedAt: "2026-06-15",
    periodOfPerformanceStart: "2026-07-01",
    periodOfPerformanceEnd: "2027-06-30",
    placeOfPerformance: "Arlington, VA",
    description: "No-CUI contract intake record.",
    dataHandlingPosture: "FciOnly",
    createdAt: "2026-06-15T12:00:00Z",
    updatedAt: null
  },
  clauseLibraryItem: {
    id: "far-52-204-27",
    source: "FAR 52.204-27",
    number: "52.204-27",
    title: "Prohibition on a ByteDance Covered Application",
    category: "ByteDance",
    plainEnglishSummary: "Prevent covered ByteDance applications on certain government or contractor information technology.",
    sourceUrl: "https://www.acquisition.gov/far/52.204-27",
    lastReviewedAt: "2026-06-03",
    reviewedByUserId: null,
    reviewState: "Published",
    clauseTextVersion: "current",
    clauseEffectiveAt: null,
    supersededByClauseId: null,
    supersededAt: null,
    confidence: "high",
    requiresFlowDown: false,
    isMappable: true
  },
  contractClause: {
    id: "55555555-5555-5555-5555-555555555551",
    contractId: "88888888-8888-8888-8888-888888888881",
    clauseLibraryId: "far-52-204-27",
    clauseNumber: "52.204-27",
    title: "Prohibition on a ByteDance Covered Application",
    source: "Far",
    sourceUrl: "https://www.acquisition.gov/far/52.204-27",
    lastReviewedAt: "2026-06-03",
    reviewedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc3",
    nextReviewDueAt: "2027-06-03",
    confidence: "high",
    requiresExpertReview: false,
    reviewState: "Published",
    attachmentReason: "Required by prime flow-down.",
    sourceDocumentReference: "flowdown.pdf section 4",
    attachedAt: "2026-06-15T12:00:00Z",
    attachedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1"
  },
  contractDocument: {
    id: "77777777-7777-7777-7777-777777777771",
    contractId: "88888888-8888-8888-8888-888888888881",
    type: "StatementOfWork",
    fileName: "sow.pdf",
    contentType: "application/pdf",
    sizeBytes: 2048,
    storageUri: "pending://contracts/88888888-8888-8888-8888-888888888881/documents/77777777-7777-7777-7777-777777777771/sow.pdf",
    extractedTextHash: null,
    validationStatus: "accepted",
    malwareScanStatus: "scan-pending",
    noticeVersion: "no-cui-mvp-v1",
    uploadedAt: "2026-06-15T12:00:00Z",
    uploadedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
    containsPotentialCui: false,
    classification: {
      classification: "Unclassified",
      source: "UserSelected",
      confidence: null,
      reviewedByUserId: null,
      reviewedAt: null,
      reason: "Test fixture.",
      isApprovedDemoContent: false
    }
  },
  contractDeliverable: {
    id: "66666666-6666-6666-6666-666666666661",
    contractId: "88888888-8888-8888-8888-888888888881",
    name: "Monthly status report",
    description: "Submit the monthly performance package to the prime.",
    dueAt: "2026-06-01",
    ownerFunction: "Contracts",
    status: "InProgress",
    isOverdue: true
  },
  calendarEvents: [
    {
      id: "task:11111111-1111-1111-1111-111111111111",
      title: "Obligation follow-up",
      date: "2026-06-01",
      category: "task",
      status: "open",
      riskLevel: "High",
      ownerFunction: "contracts",
      module: "Obligations",
      relatedEntityType: "obligation",
      relatedEntityId: "obligation-fci-safeguards",
      contractId: "88888888-8888-8888-8888-888888888881",
      isOverdue: true
    },
    {
      id: "deliverable:22222222-2222-2222-2222-222222222222",
      title: "Monthly status report",
      date: "2026-07-15",
      category: "deliverable",
      status: "InProgress",
      riskLevel: "Medium",
      ownerFunction: "contracts",
      module: "Contract",
      relatedEntityType: "contract",
      relatedEntityId: "88888888-8888-8888-8888-888888888881",
      contractId: "88888888-8888-8888-8888-888888888881",
      isOverdue: false
    },
    {
      id: "report:33333333-3333-3333-3333-333333333333",
      title: "Compliance status report",
      date: "2026-07-20",
      category: "report",
      status: "Complete",
      riskLevel: "Low",
      ownerFunction: "reports",
      module: "Reports",
      relatedEntityType: "report",
      relatedEntityId: "33333333-3333-3333-3333-333333333333",
      contractId: null,
      isOverdue: false
    }
  ],
  cmmcAssessment: {
    id: "c131c131-c131-c131-c131-c131c131c131",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    name: "Level 1 workspace",
    type: "Readiness",
    level: "Level1",
    framework: "FAR-52.204-21",
    status: "Planned",
    startedAt: "2026-06-15",
    completedAt: null,
    affirmationDueAt: "2027-06-15",
    ownerFunction: "Security",
    companyProfileId: null,
    contractIds: [],
    controlSummary: {
      total: 0,
      implemented: 0,
      partiallyImplemented: 0,
      notStarted: 0,
      notApplicable: 0,
      needsReview: 0,
      completionPercentage: 0
    },
    openPoamItemCount: 1,
    overduePoamItemCount: 1,
    createdAt: "2026-06-15T12:00:00Z",
    updatedAt: null
  },
  cmmcControl: {
    assessmentId: "c131c131-c131-c131-c131-c131c131c131",
    controlId: "AC.L1-3.1.1",
    title: "Authorized access control",
    family: "Access Control",
    requirement: "Limit information system access to authorized users, processes, and devices.",
    assessmentObjective: "Determine whether authorized access is identified and enforced.",
    sourceName: "CMMC Level 1 baseline",
    sourceUrl: "https://dodcio.defense.gov/CMMC/Resources-Documentation/",
    sourceLastReviewedAt: "2026-06-15",
    sourceConfidence: "high",
    status: "Implemented",
    result: "Met",
    evidenceItemIds: ["edededed-eded-eded-eded-edededededed"],
    taskIds: ["11111111-1111-1111-1111-111111111111"],
    assetIds: ["22222222-2222-2222-2222-222222222222"],
    poamItemIds: ["33333333-3333-3333-3333-333333333333"],
    assessedByUserId: null,
    assessedAt: "2026-06-15",
    notes: "Evidence reviewed.",
    reviewedBy: "99999999-9999-9999-9999-999999999999",
    reviewedAtUtc: "2026-06-15T12:00:00Z",
    reviewStatus: "Accepted",
    reviewNotes: "Evidence reviewed.",
    linkedEvidence: [
      {
        id: "edededed-eded-eded-eded-edededededed",
        title: "Access control policy",
        reviewStatus: "Approved",
        reviewedBy: "99999999-9999-9999-9999-999999999999",
        reviewedAtUtc: "2026-06-15T12:00:00Z"
      }
    ],
    openPoamItems: [
      {
        id: "33333333-3333-3333-3333-333333333333",
        title: "MFA evidence gap",
        severity: "High",
        status: "Open",
        dueDate: "2026-07-15"
      }
    ]
  },
  cmmcPoamItem: {
    id: "p133p133-1331-4331-9331-133133133133",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    assessmentId: "c131c131-c131-c131-c131-c131c131c131",
    controlId: "AC.L1-3.1.1",
    weakness: "MFA evidence gap",
    plannedRemediation: "Collect configuration export and validate access review.",
    riskLevel: "High",
    status: "Open",
    ownerUserId: null,
    ownerFunction: "Security",
    targetCompletionAt: "2026-07-15",
    completedAt: null,
    remediationTaskId: "44444444-4444-4444-4444-444444444444",
    evidenceItemIds: [],
    isOverdue: true,
    createdAt: "2026-06-15T12:00:00Z",
    updatedAt: null
  },
  subcontractor: {
    id: "51515151-5151-5151-5151-515151515151",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    name: "Mission Supplier LLC",
    uei: "SUBUEI123456",
    cageCode: "7SUB1",
    status: "Prospective",
    roleDescription: "CUI helpdesk support",
    smallBusinessStatus: "Small",
    cmmcStatus: "Level 1 complete",
    insuranceExpiresAt: "2027-01-31",
    ndaStatus: "Executed",
    workshareDescription: "Tier 2 support workshare",
    worksharePercentage: 35.5,
    hasFciAccess: true,
    hasCuiAccess: true,
    hasExportControlledAccess: true,
    requiredCmmcLevel: "Level 2",
    contactName: "Jane Contracts",
    contactEmail: "jane@example.com",
    contactPhone: "555-0100",
    contactTitle: "Contracts Manager",
    contractIds: ["88888888-8888-8888-8888-888888888881"],
    createdAt: "2026-06-15T12:00:00Z",
    updatedAt: null
  },
  evidenceMetadata: {
    id: "edededed-eded-eded-eded-edededededed",
    tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
    title: "Access control policy",
    type: "Policy",
    ownerFunction: "Security",
    status: "Requested",
    effectiveAt: "2026-01-15",
    expiresAt: "2026-08-15",
    tags: ["policy", "access-control"],
    description: "Policy evidence for access control obligations.",
    obligationIds: ["obligation-fci-safeguards"],
    controlIds: ["AC.L1-3.1.1"],
    contractIds: [],
    vendorIds: [],
    subcontractorIds: [],
    employeeIds: [],
    reportIds: [],
    classification: {
      classification: "Unclassified",
      source: "UserSelected",
      confidence: null,
      reviewedByUserId: null,
      reviewedAt: null,
      reason: "Test fixture.",
      isApprovedDemoContent: false
    },
    createdAt: "2026-06-15T12:00:00Z",
    updatedAt: null
  },
  obligationDashboardItem: {
    id: "55555555555555555555555555555551:obligation-fci-safeguards",
    contractId: "88888888-8888-8888-8888-888888888881",
    contractNumber: "W15QKN-26-C-0001",
    contractTitle: "Base operations support services",
    contractClauseId: "55555555-5555-5555-5555-555555555551",
    clauseNumber: "52.204-21",
    obligationId: "obligation-fci-safeguards",
    source: "FAR 52.204-21",
    sourceUrl: "https://www.acquisition.gov/far/52.204-21",
    title: "Apply FCI safeguards",
    plainEnglishSummary: "Apply basic safeguarding controls to systems that handle FCI.",
    requiredAction: "Apply basic safeguarding controls.",
    ownerFunction: "IT/security",
    assignedUserId: null,
    assignedUserDisplayName: null,
    assignedRoleName: null,
    riskLevel: "High",
    status: "Open",
    statusCode: "open",
    dueAt: "2026-06-01",
    module: "Cybersecurity",
    isOverdue: true,
    isHighRisk: true,
    evidenceExamples: ["Access control policy"],
    confidence: "high",
    lastReviewedAt: "2026-06-03",
    requiresExpertReview: false
  },
  obligationDetail: {
    id: "55555555555555555555555555555551:obligation-fci-safeguards",
    contractId: "88888888-8888-8888-8888-888888888881",
    contractNumber: "W15QKN-26-C-0001",
    contractTitle: "Base operations support services",
    contractClauseId: "55555555-5555-5555-5555-555555555551",
    clauseNumber: "52.204-21",
    clauseTitle: "Basic Safeguarding",
    obligationId: "obligation-fci-safeguards",
    source: "FAR 52.204-21",
    sourceUrl: "https://www.acquisition.gov/far/52.204-21",
    title: "Apply FCI safeguards",
    plainEnglishSummary: "Apply basic safeguarding controls to systems that handle FCI.",
    triggerCondition: "Contract involves FCI.",
    requiredAction: "Apply basic safeguarding controls.",
    ownerFunction: "IT/security",
    assignedUserId: null,
    assignedUserDisplayName: null,
    assignedRoleName: null,
    riskLevel: "High",
    status: "Open",
    statusCode: "open",
    dueAt: "2026-06-01",
    module: "Cybersecurity",
    isOverdue: true,
    isHighRisk: true,
    flowDownRequired: true,
    flowDownRequirement: "Flow down to subcontractors handling FCI.",
    evidenceExamples: ["Access control policy"],
    confidence: "high",
    lastReviewedAt: "2026-06-03",
    requiresExpertReview: true,
    linkedTasks: [
      {
        id: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa9",
        title: "Collect MFA configuration",
        status: "Open",
        statusCode: "open",
        dueAt: "2026-07-15",
        ownerFunction: "IT/security",
        riskLevel: "High"
      }
    ],
    linkedEvidence: [
      {
        id: "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeee9",
        name: "Access control policy",
        status: "Approved",
        type: "Policy",
        expiresAt: "2027-06-30",
        originalFileName: "access-control-policy.pdf"
      }
    ]
  }
}));

vi.mock("@/lib/api", () => ({
  getApiHeaders: async () => ({}),
  getAiOutputs: vi.fn().mockResolvedValue([]),
  getAiOutputReviewHistory: vi.fn().mockResolvedValue([]),
  reviewAiOutput: vi.fn(),
  linkAiOutputToDeliverable: vi.fn(),
  exportAiOutputs: vi.fn().mockResolvedValue({ tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1", logCount: 0, exportedAt: "2026-09-12T00:00:00Z", logs: [] }),
  getAssistantExpertReviewItems: vi.fn().mockResolvedValue([]),
  getGuardedAssistantAnswer: vi.fn(),
  resolveExpertReviewItem: vi.fn(),
  getClassifiedContent: vi.fn().mockResolvedValue([]),
  getClassifiedContentDetail: vi.fn(),
  getClassificationHistory: vi.fn().mockResolvedValue([]),
  reviewContentClassification: vi.fn(),
  getCuiSupportEscalations: vi.fn().mockResolvedValue([]),
  getCuiSupportEscalationReport: vi.fn().mockResolvedValue({ openCount: 0, resolvedCount: 0, overdueCount: 0, byStatus: {}, bySeverity: {} }),
  createCuiSupportEscalation: vi.fn(),
  updateCuiSupportEscalation: vi.fn(),
  changeCuiSupportEscalationStatus: vi.fn(),
  resolveCuiSupportEscalation: vi.fn(),
  getClassifiedNotes: vi.fn().mockResolvedValue([]),
  getClassifiedNote: vi.fn(),
  saveClassifiedNote: vi.fn(),
  getPublishedDataHandlingNotice: vi.fn().mockResolvedValue(null),
  getDataHandlingNoticeAcknowledgements: vi.fn().mockResolvedValue([]),
  acknowledgeDataHandlingNotice: vi.fn().mockResolvedValue({ data: null, error: "Not configured" }),
  acceptClauseCandidate: acceptClauseCandidateMock,
  archiveReport: archiveReportMock,
  approveCuiReadyApprovalChecklist: approveCuiReadyApprovalChecklistMock,
  assignContractObligationOwner: assignContractObligationOwnerMock,
  attachContractClause: attachContractClauseMock,
  createTenantInvitation: createTenantInvitationMock,
  createCmmcAssessment: createCmmcAssessmentMock,
  createCmmcPoamItem: createCmmcPoamItemMock,
  createSprsScoreCalculation: createSprsScoreCalculationMock,
  createSubcontractorEvidenceRequest: createSubcontractorEvidenceRequestMock,
  createSubcontractorFlowDown: createSubcontractorFlowDownMock,
  createSubcontractor: createSubcontractorMock,
  createContractDeliverable: createContractDeliverableMock,
  createContract: createContractMock,
  uploadContractDocumentFile: createContractDocumentMock,
  createCuiReadyApprovalChecklist: createCuiReadyApprovalChecklistMock,
  createEvidenceMetadata: createEvidenceMetadataMock,
  deleteContractDocument: deleteContractDocumentMock,
  getCalendarEvents: getCalendarEventsMock,
  getCmmcAssessments: getCmmcAssessmentsMock,
  getCmmcControlLibrary: getCmmcControlLibraryMock,
  getCmmcControlStatuses: getCmmcControlStatusesMock,
  getCmmcPoamItems: getCmmcPoamItemsMock,
  getSprsScoringRuleSets: getSprsScoringRuleSetsMock,
  getSprsScoreCalculations: getSprsScoreCalculationsMock,
  getSspSections: vi.fn().mockResolvedValue([]),
  getSspNarratives: vi.fn().mockResolvedValue([]),
  createSspSection: vi.fn(),
  updateSspSection: vi.fn(),
  changeSspSectionStatus: vi.fn(),
  generateSspNarrative: vi.fn(),
  editSspNarrative: vi.fn(),
  approveSspNarrative: vi.fn(),
  compareSspNarrative: vi.fn(),
  getSspExportPackages: vi.fn().mockResolvedValue([]),
  createSspExportPackage: vi.fn(),
  getSspExportPolicy: vi.fn().mockResolvedValue({ requireIndependentApproval: true, version: 0, updatedAt: null, updatedByUserId: null }),
  updateSspExportPolicy: vi.fn(),
  getSubcontractors: getSubcontractorsMock,
  getSubcontractorEvidenceRequests: getSubcontractorEvidenceRequestsMock,
  getSubcontractorFlowDowns: getSubcontractorFlowDownsMock,
  getApprovedEvidencePackages: getApprovedEvidencePackagesMock,
  getCompanyProfile: getCompanyProfileMock,
  getApplicabilityFacts: vi.fn().mockResolvedValue([]),
  getContractClauses: getContractClausesMock,
  getContractLaborApplicabilities: vi.fn().mockResolvedValue([]),
  createLaborApplicability: vi.fn(),
  updateLaborApplicability: vi.fn(),
  updateLaborApplicabilityStatus: vi.fn(),
  uploadLaborWageDetermination: vi.fn(),
  getContractLaborCategories: vi.fn().mockResolvedValue([]),
  getContractLaborAssignments: vi.fn().mockResolvedValue([]),
  getLaborClassificationEmployees: vi.fn().mockResolvedValue([]),
  createLaborCategory: vi.fn(),
  deactivateLaborCategory: vi.fn(),
  createLaborAssignment: vi.fn(),
  deactivateLaborAssignment: vi.fn(),
  reclassifyLaborAssignment: vi.fn(),
  reviewLaborAssignment: vi.fn(),
  getContractDeliverables: getContractDeliverablesMock,
  getContractEsrsApplicabilities: vi.fn().mockResolvedValue([]),
  getContractEsrsReportData: vi.fn().mockResolvedValue([]),
  getContractSubcontractingPlanReportData: vi.fn().mockResolvedValue([]),
  getCurrentSprSchemaProfile: vi.fn().mockResolvedValue({ version: "1.0", priorFiscalYearsAllowed: 9, categories: [] }),
  createContractSubcontractingPlanReportData: vi.fn(),
  updateContractSubcontractingPlanReportData: vi.fn(),
  reviewContractSubcontractingPlanReportData: vi.fn(),
  importSubcontractingPlanReportDataCsv: vi.fn(),
  downloadSubcontractingPlanReportDataTemplate: vi.fn(),
  getSprReportPackages: vi.fn().mockResolvedValue([]),
  getSprSubmissionCapability: vi.fn().mockResolvedValue({ enabled: false, reason: "No provider configured." }),
  getSprManualSubmissionReceipts: vi.fn().mockResolvedValue([]),
  createSprReportPackage: vi.fn(),
  reviewSprReportPackage: vi.fn(),
  createSprManualSubmissionReceipt: vi.fn(),
  downloadSprReportPackage: vi.fn(),
  getEsrsScheduleTemplates: vi.fn().mockResolvedValue([]),
  createEsrsApplicability: vi.fn(),
  updateEsrsApplicability: vi.fn(),
  updateEsrsApplicabilityStatus: vi.fn(),
  getContractDocumentExtractionResults: getContractDocumentExtractionResultsMock,
  getContractDocuments: getContractDocumentsMock,
  getContractObligationDetail: getContractObligationDetailMock,
  getContractObligations: getContractObligationsMock,
  getContracts: getContractsMock,
  getContentClassificationReviewItems: getContentClassificationReviewItemsMock,
  getCuiReadyApprovalChecklists: getCuiReadyApprovalChecklistsMock,
  getEvidenceItems: getEvidenceItemsMock,
  getEvidencePackage: getEvidencePackageMock,
  getRecentReports: getRecentReportsMock,
  getReportArtifact: getReportArtifactMock,
  getReportExport: getReportExportMock,
  getNotificationPreferences: getNotificationPreferencesMock,
  getNotifications: getNotificationsMock,
  getObligationAssignmentCandidates: getObligationAssignmentCandidatesMock,
  getPublishedSharedResponsibilityMatrix: getPublishedSharedResponsibilityMatrixMock,
  getPortalPackageActivityReport: getPortalPackageActivityReportMock,
  getSharedPortalPackages: getSharedPortalPackagesMock,
  getExternalPortalInvitations: vi.fn().mockResolvedValue([]),
  createExternalPortalInvitation: vi.fn(),
  resendExternalPortalInvitation: vi.fn(),
  extendExternalPortalInvitation: vi.fn(),
  revokeExternalPortalInvitation: vi.fn(),
  getExternalPortalAccessHistory: vi.fn().mockResolvedValue([]),
  expireSharedPortalPackage: vi.fn(),
  revokeSharedPortalPackage: vi.fn(),
  supersedeSharedPortalPackage: vi.fn(),
  reissueSharedPortalPackage: vi.fn(),
  archiveSharedPortalPackage: vi.fn(),
  getSharedResponsibilityMatrixAcknowledgements: getSharedResponsibilityMatrixAcknowledgementsMock,
  generateCmmcReadinessReport: generateCmmcReadinessReportMock,
  generateSprsReadinessReport: generateSprsReadinessReportMock,
  generateComplianceStatusReport: generateComplianceStatusReportMock,
  generateContractClauseObligations: generateContractClauseObligationsMock,
  generateEvidencePackage: generateEvidencePackageMock,
  generateSubcontractorComplianceReport: generateSubcontractorComplianceReportMock,
  markClauseCandidateNeedsClarification: markClauseCandidateNeedsClarificationMock,
  markNotificationRead: markNotificationReadMock,
  runDueDateReminders: runDueDateRemindersMock,
  revokeTenantInvitation: revokeTenantInvitationMock,
  removeContractClause: removeContractClauseMock,
  rejectClauseCandidate: rejectClauseCandidateMock,
  rejectCuiReadyApprovalChecklist: rejectCuiReadyApprovalChecklistMock,
  restoreReport: restoreReportMock,
  requestReportPdfExport: requestReportPdfExportMock,
  downloadReportExport: downloadReportExportMock,
  reclassifyEvidenceItem: reclassifyEvidenceItemMock,
  saveCompanyProfile: saveCompanyProfileMock,
  searchClauseLibrary: searchClauseLibraryMock,
  selectMyTenantWorkspace: selectMyTenantWorkspaceMock,
  selectTenant: selectTenantMock,
  startContractDocumentExtraction: startContractDocumentExtractionMock,
  supersedeClauseCandidate: supersedeClauseCandidateMock,
  supersedeCuiReadyApprovalChecklist: supersedeCuiReadyApprovalChecklistMock,
  submitCuiReadyApprovalChecklist: submitCuiReadyApprovalChecklistMock,
  updateCuiReadyApprovalChecklistItem: updateCuiReadyApprovalChecklistItemMock,
  updateCmmcAssessment: updateCmmcAssessmentMock,
  updateContractDeliverable: updateContractDeliverableMock,
  updateContractObligationStatus: updateContractObligationStatusMock,
  updateContract: updateContractMock,
  updateEvidenceMetadata: updateEvidenceMetadataMock,
  updateNotificationPreferences: updateNotificationPreferencesMock,
  updateSubcontractorFlowDown: updateSubcontractorFlowDownMock,
  acknowledgeNoCuiNotice: acknowledgeNoCuiNoticeMock,
  acknowledgeSharedResponsibilityMatrix: acknowledgeSharedResponsibilityMatrixMock,
  editClauseCandidate: editClauseCandidateMock,createEvidenceUploadIntent: createEvidenceUploadIntentMock,
  fallbackAccess: {
    tenantId: null,
    userId: null,
    userEmail: null,
    roles: [],
    permissions: [],
    rolePermissionMatrix: {}
  },
  fallbackNoCuiAcknowledgementStatus: {
    isAcknowledged: false,
    noticeVersion: "no-cui-mvp-v1",
    noticeCopy:
      "The FeDril MVP is compliance management only and is not ready to store CUI. Do not upload CUI, classified information, ITAR/export-controlled technical data, SSNs, payroll, bank or tax details, protected medical or disability data, passwords, secrets, private keys, unrestricted security logs, or other prohibited sensitive content.",
    tenantId: null,
    acknowledgedByUserId: null,
    acknowledgedAt: null
  },
  fallbackOverview,
  getComplianceOverview: getComplianceOverviewMock,
  getCurrentUserAccess: getCurrentUserAccessMock,
  getDevelopmentTestingContext: getDevelopmentTestingContextMock,
  getMyTenantWorkspaces: getMyTenantWorkspacesMock,
  getSelectedDevelopmentRole: getSelectedDevelopmentRoleMock,
  getSelectedDevelopmentUserId: getSelectedDevelopmentUserIdMock,
  getSelectedTenantId: getSelectedTenantIdMock,
  getTenant: getTenantMock,
  getTenantDataHandlingModeHistory: getTenantDataHandlingModeHistoryMock,
  getAuditLogEntityTypes: getAuditLogEntityTypesMock,
  getAuditLogs: getAuditLogsMock,
  exportCuiAuditLogs: exportCuiAuditLogsMock,
  fallbackAuditLogs: {
    items: [],
    page: 1,
    pageSize: 5,
    totalCount: 0,
    hasNextPage: false,
    hasPreviousPage: false
  },
  getNoCuiAcknowledgementStatus: getNoCuiAcknowledgementStatusMock,
  getTenantInvitations: getTenantInvitationsMock,
  getTenantMembers: getTenantMembersMock,
  selectDevelopmentTestingContext: selectDevelopmentTestingContextMock,
  updateTenantDataHandlingMode: updateTenantDataHandlingModeMock
,
  updateTenantMemberStatus: updateTenantMemberStatusMock}));

import { App } from "@/App";

const reportDisclaimer =
  "Workflow guidance only. This report is not legal advice, a certification decision, an assessor determination, a contracting-officer determination, or a government endorsement.";

describe("App", () => {
  beforeEach(() => {
    window.location.hash = "";
    acknowledgeNoCuiNoticeMock.mockReset();
    acknowledgeSharedResponsibilityMatrixMock.mockReset();
    acceptClauseCandidateMock.mockReset();
    editClauseCandidateMock.mockReset();
    approveCuiReadyApprovalChecklistMock.mockReset();
    assignContractObligationOwnerMock.mockReset();
    attachContractClauseMock.mockReset();
    createEvidenceUploadIntentMock.mockReset();
    createEvidenceMetadataMock.mockReset();
    createCmmcAssessmentMock.mockReset();
    createCmmcPoamItemMock.mockReset();
    createSubcontractorEvidenceRequestMock.mockReset();
    createSubcontractorFlowDownMock.mockReset();
    createSubcontractorMock.mockReset();
    createContractDeliverableMock.mockReset();
    createContractMock.mockReset();
    createContractDocumentMock.mockReset();
    createCuiReadyApprovalChecklistMock.mockReset();
    createTenantInvitationMock.mockReset();
    deleteContractDocumentMock.mockReset();
    updateContractDeliverableMock.mockReset();
    updateContractObligationStatusMock.mockReset();
    updateContractMock.mockReset();
    updateEvidenceMetadataMock.mockReset();
    updateNotificationPreferencesMock.mockReset();
    updateSubcontractorFlowDownMock.mockReset();
    saveCompanyProfileMock.mockReset();
    markNotificationReadMock.mockReset();
    markClauseCandidateNeedsClarificationMock.mockReset();
    runDueDateRemindersMock.mockReset();
    revokeTenantInvitationMock.mockReset();
    generateCmmcReadinessReportMock.mockReset();
    generateSprsReadinessReportMock.mockReset();
    generateComplianceStatusReportMock.mockReset();
    generateContractClauseObligationsMock.mockReset();
    generateEvidencePackageMock.mockReset();
    generateSubcontractorComplianceReportMock.mockReset();
    removeContractClauseMock.mockReset();
    rejectClauseCandidateMock.mockReset();
    rejectCuiReadyApprovalChecklistMock.mockReset();
    reclassifyEvidenceItemMock.mockReset();
    startContractDocumentExtractionMock.mockReset();
    supersedeClauseCandidateMock.mockReset();
    supersedeCuiReadyApprovalChecklistMock.mockReset();
    submitCuiReadyApprovalChecklistMock.mockReset();
    updateCuiReadyApprovalChecklistItemMock.mockReset();
    updateCmmcAssessmentMock.mockReset();
    getComplianceOverviewMock.mockReset();
    getCurrentUserAccessMock.mockReset();
    getDevelopmentTestingContextMock.mockReset();
    getMyTenantWorkspacesMock.mockReset();
    getSelectedDevelopmentRoleMock.mockReset();
    getSelectedDevelopmentUserIdMock.mockReset();
    getSelectedTenantIdMock.mockReset();
    selectDevelopmentTestingContextMock.mockReset();
    selectMyTenantWorkspaceMock.mockReset();
    selectTenantMock.mockReset();
    getTenantMock.mockReset();
    getTenantDataHandlingModeHistoryMock.mockReset();
    getAuditLogEntityTypesMock.mockReset();
    getAuditLogsMock.mockReset();
    exportCuiAuditLogsMock.mockReset();
    getCalendarEventsMock.mockReset();
    getCmmcAssessmentsMock.mockReset();
    getCmmcControlLibraryMock.mockReset();
    getCmmcControlStatusesMock.mockReset();
    getCmmcPoamItemsMock.mockReset();
    getSubcontractorsMock.mockReset();
    getSubcontractorEvidenceRequestsMock.mockReset();
    getSubcontractorFlowDownsMock.mockReset();
    getApprovedEvidencePackagesMock.mockReset();
    getNoCuiAcknowledgementStatusMock.mockReset();
    getNotificationPreferencesMock.mockReset();
    getNotificationsMock.mockReset();
    getObligationAssignmentCandidatesMock.mockReset();
    getPublishedSharedResponsibilityMatrixMock.mockReset();
    getPortalPackageActivityReportMock.mockReset();
    getSharedPortalPackagesMock.mockReset();
    getSharedResponsibilityMatrixAcknowledgementsMock.mockReset();
    getTenantInvitationsMock.mockReset();
    getTenantMembersMock.mockReset();
    updateTenantDataHandlingModeMock.mockReset();
    updateTenantMemberStatusMock.mockReset();
    getContractsMock.mockReset();
    getContentClassificationReviewItemsMock.mockReset();
    getCuiReadyApprovalChecklistsMock.mockReset();
    getEvidenceItemsMock.mockReset();
    getEvidencePackageMock.mockReset();
    getRecentReportsMock.mockReset();
    getReportArtifactMock.mockReset();
    getReportExportMock.mockReset();
    archiveReportMock.mockReset();
    restoreReportMock.mockReset();
    requestReportPdfExportMock.mockReset();
    downloadReportExportMock.mockReset();
    getContractClausesMock.mockReset();
    getContractDeliverablesMock.mockReset();
    getContractDocumentExtractionResultsMock.mockReset();
    getContractDocumentsMock.mockReset();
    getContractObligationDetailMock.mockReset();
    getContractObligationsMock.mockReset();
    searchClauseLibraryMock.mockReset();
    getSelectedTenantIdMock.mockReturnValue("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1");
    getSelectedDevelopmentRoleMock.mockReturnValue("Owner");
    getSelectedDevelopmentUserIdMock.mockReturnValue("cccccccc-cccc-cccc-cccc-ccccccccccc1");
    getDevelopmentTestingContextMock.mockResolvedValue({
      tenants: [
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          displayName: "Primary workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          isSelectable: true,
          unavailableReason: null
        }
      ],
      personas: [
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          email: "owner@example.test",
          displayName: "Workspace Owner",
          roleName: "Owner"
        }
      ],
      roles: ["Owner", "Admin", "Compliance Manager", "Contributor", "Auditor", "Advisor"]
    });
    getMyTenantWorkspacesMock.mockResolvedValue({
      preferredTenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      tenants: [
        {
          membershipId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1",
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          displayName: "Primary workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          membershipStatus: "Active",
          roleName: "Admin",
          lastAccessedAt: null,
          isSelectable: true,
          unavailableReason: null
        }
      ]
    });
    getAuditLogsMock.mockResolvedValue({
      items: [],
      page: 1,
      pageSize: 5,
      totalCount: 0,
      hasNextPage: false,
      hasPreviousPage: false
    });
    getAuditLogEntityTypesMock.mockResolvedValue([]);
    exportCuiAuditLogsMock.mockResolvedValue({ data: null, error: null });
    getApprovedEvidencePackagesMock.mockResolvedValue([]);
    getSharedPortalPackagesMock.mockResolvedValue([]);
    getPortalPackageActivityReportMock.mockResolvedValue({
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      activities: []
    });
    getRecentReportsMock.mockResolvedValue([]);
    getSubcontractorFlowDownsMock.mockResolvedValue([]);
    getSubcontractorEvidenceRequestsMock.mockResolvedValue([]);
    getNotificationPreferencesMock.mockResolvedValue({
      id: "16161616-1616-1616-1616-161616161616",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      roleName: "Admin",
      assignmentNotificationsEnabled: true,
      dueSoonNotificationsEnabled: true,
      overdueNotificationsEnabled: true,
      evidenceRequestNotificationsEnabled: true,
      certificationRenewalNotificationsEnabled: true,
      cmmcAffirmationNotificationsEnabled: true,
      createdAt: "2026-06-15T14:00:00Z",
      updatedAt: null
    });
    updateNotificationPreferencesMock.mockImplementation((request) =>
      Promise.resolve({
        data: {
          id: "16161616-1616-1616-1616-161616161616",
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          roleName: "Admin",
          ...request,
          createdAt: "2026-06-15T14:00:00Z",
          updatedAt: "2026-06-15T14:05:00Z"
        },
        error: null
      })
    );
    runDueDateRemindersMock.mockResolvedValue({
      data: {
        upcomingSelected: 1,
        overdueSelected: 1,
        created: 2,
        skipped: 0,
        failed: 0,
        items: []
      },
      error: null
    });
    getNotificationsMock.mockResolvedValue([]);
    getObligationAssignmentCandidatesMock.mockResolvedValue([]);
    getTenantMock.mockResolvedValue({
      id: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      displayName: "Acme GovCon",
      status: "Active",
      dataPosture: "No-CUI / compliance management only",
      dataHandlingMode: "NoCui",
      trialEndsAt: null,
      createdAt: "2026-06-01T00:00:00Z",
      updatedAt: null
    });
    getTenantDataHandlingModeHistoryMock.mockResolvedValue([]);
    updateTenantDataHandlingModeMock.mockResolvedValue({
      data: {
        id: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
        displayName: "Acme GovCon",
        status: "Active",
        dataPosture: "No-CUI / compliance management only",
        dataHandlingMode: "NoCui",
        trialEndsAt: null,
        createdAt: "2026-06-01T00:00:00Z",
        updatedAt: "2026-06-15T14:05:00Z"
      },
      error: null
    });
    getPublishedSharedResponsibilityMatrixMock.mockResolvedValue(null);
    getSharedResponsibilityMatrixAcknowledgementsMock.mockResolvedValue([]);
    markNotificationReadMock.mockImplementation((notificationId) =>
      Promise.resolve({
        data: {
          ...notification,
          id: notificationId,
          readAt: "2026-06-15T14:05:00Z"
        },
        error: null
      })
    );
    getNoCuiAcknowledgementStatusMock.mockResolvedValue({
      isAcknowledged: false,
      noticeVersion: "no-cui-mvp-v1",
      noticeCopy:
        "The FeDril MVP is compliance management only and is not ready to store CUI. Do not upload CUI, classified information, ITAR/export-controlled technical data, SSNs, payroll, bank or tax details, protected medical or disability data, passwords, secrets, private keys, unrestricted security logs, or other prohibited sensitive content.",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      acknowledgedByUserId: null,
      acknowledgedAt: null
    });
    getCompanyProfileMock.mockResolvedValue(profile);
    getContractsMock.mockResolvedValue([]);
    getContentClassificationReviewItemsMock.mockResolvedValue([]);
    getCuiReadyApprovalChecklistsMock.mockResolvedValue([]);
    getEvidenceItemsMock.mockResolvedValue([]);
    getCmmcAssessmentsMock.mockResolvedValue([]);
    getCmmcControlLibraryMock.mockResolvedValue([]);
    getCmmcControlStatusesMock.mockResolvedValue([]);
    getCmmcPoamItemsMock.mockResolvedValue([]);
    getSprsScoringRuleSetsMock.mockResolvedValue([]);
    getSprsScoreCalculationsMock.mockResolvedValue([]);
    createSprsScoreCalculationMock.mockResolvedValue({ data: null, error: null });
    getSubcontractorsMock.mockResolvedValue([]);
    getCalendarEventsMock.mockResolvedValue([]);
    getContractClausesMock.mockResolvedValue([]);
    getContractDeliverablesMock.mockResolvedValue([]);
    getContractDocumentExtractionResultsMock.mockResolvedValue(null);
    getContractDocumentsMock.mockResolvedValue([]);
    getContractObligationDetailMock.mockResolvedValue(null);
    getContractObligationsMock.mockResolvedValue([]);
    searchClauseLibraryMock.mockResolvedValue([]);
    saveCompanyProfileMock.mockImplementation((request) =>
      Promise.resolve({
        data: {
          ...profile,
          ...request,
          id: profile.id,
          tenantId: profile.tenantId,
          completionPercentage: request.completeProfile ? 100 : 62,
          isComplete: request.completeProfile,
          validationErrors: {},
          createdAt: profile.createdAt,
          updatedAt: "2026-06-15T13:00:00Z"
        },
        error: null
      })
    );
    createContractMock.mockImplementation((request) =>
      Promise.resolve({
        data: {
          ...contract,
          ...request,
          id: "88888888-8888-8888-8888-888888888882",
          tenantId: contract.tenantId,
          createdAt: contract.createdAt,
          updatedAt: null
        },
        error: null
      })
    );
    createEvidenceMetadataMock.mockImplementation((request) =>
      Promise.resolve({
        data: {
          ...evidenceMetadata,
          ...request,
          id: "edededed-eded-eded-eded-ededededede2",
          createdAt: evidenceMetadata.createdAt,
          updatedAt: null
        },
        error: null
      })
    );
    createCmmcAssessmentMock.mockImplementation((request) =>
      Promise.resolve({
        data: {
          ...cmmcAssessment,
          ...request,
          id: "c232c232-c232-c232-c232-c232c232c232",
          tenantId: cmmcAssessment.tenantId,
          controlSummary: cmmcAssessment.controlSummary,
          createdAt: cmmcAssessment.createdAt,
          updatedAt: "2026-06-15T13:30:00Z"
        },
        error: null
      })
    );
    updateCmmcAssessmentMock.mockImplementation((assessmentId, request) =>
      Promise.resolve({
        data: {
          ...cmmcAssessment,
          ...request,
          id: assessmentId,
          tenantId: cmmcAssessment.tenantId,
          controlSummary: cmmcAssessment.controlSummary,
          createdAt: cmmcAssessment.createdAt,
          updatedAt: "2026-06-15T14:00:00Z"
        },
        error: null
      })
    );
    createCmmcPoamItemMock.mockImplementation((_assessmentId, request) =>
      Promise.resolve({
        data: {
          ...cmmcPoamItem,
          ...request,
          id: cmmcPoamItem.id,
          tenantId: cmmcPoamItem.tenantId,
          assessmentId: cmmcPoamItem.assessmentId,
          remediationTaskId: cmmcPoamItem.remediationTaskId,
          isOverdue: cmmcPoamItem.isOverdue,
          createdAt: cmmcPoamItem.createdAt,
          updatedAt: "2026-06-15T13:45:00Z"
        },
        error: null
      })
    );
    createSubcontractorMock.mockImplementation((request) =>
      Promise.resolve({
        data: {
          ...subcontractor,
          ...request,
          id: subcontractor.id,
          tenantId: subcontractor.tenantId,
          createdAt: subcontractor.createdAt,
          updatedAt: "2026-06-15T14:00:00Z"
        },
        error: null
      })
    );
    updateEvidenceMetadataMock.mockImplementation((_evidenceItemId, request) =>
      Promise.resolve({
        data: {
          ...evidenceMetadata,
          ...request,
          updatedAt: "2026-06-15T13:00:00Z"
        },
        error: null
      })
    );
    reclassifyEvidenceItemMock.mockImplementation((_evidenceItemId, request) =>
      Promise.resolve({
        data: {
          ...evidenceMetadata,
          classification: request.classification,
          updatedAt: "2026-06-15T13:10:00Z"
        },
        error: null
      })
    );
    updateContractMock.mockImplementation((contractId, request) =>
      Promise.resolve({
        data: {
          ...contract,
          ...request,
          id: contractId,
          updatedAt: "2026-06-15T13:00:00Z"
        },
        error: null
      })
    );
    createContractDocumentMock.mockResolvedValue({ data: contractDocument, error: null });
    startContractDocumentExtractionMock.mockResolvedValue({
      data: {
        id: "18181818-1818-1818-1818-1818181818a1",
        tenantId: contract.tenantId,
        sourceDocumentId: contractDocument.id,
        requestedByUserId: allWorkflowAccess.userId,
        status: "Queued",
        requestedAt: "2026-06-17T21:15:00Z",
        startedAt: null,
        completedAt: null,
        failureReason: null
      },
      error: null
    });
    acceptClauseCandidateMock.mockResolvedValue({
      data: {
        id: "18381838-1838-1838-1838-1838183818a1",
        tenantId: contract.tenantId,
        extractionJobId: "18181818-1818-1818-1818-1818181818a1",
        sourceDocumentId: contractDocument.id,
        normalizedCitation: "FAR 52.204-21",
        rawExtractedText: "FAR 52.204-21 - Basic Safeguarding.",
        detectedTitle: "Basic Safeguarding",
        confidence: 1,
        locationMetadata: "line 1",
        matchMethod: "exact_library_match",
        clauseLibraryId: "far-52-204-21",
        reviewStatus: "accepted",
        reviewedByUserId: allWorkflowAccess.userId,
        reviewedAt: "2026-06-17T21:19:00Z",
        decisionNote: null,
        decisionReason: "Reviewed from contract document extraction results.",
        createdAt: "2026-06-17T21:18:00Z"
      },
      error: null
    });
    rejectClauseCandidateMock.mockResolvedValue({
      data: {
        id: "18381838-1838-1838-1838-1838183818a1",
        tenantId: contract.tenantId,
        extractionJobId: "18181818-1818-1818-1818-1818181818a1",
        sourceDocumentId: contractDocument.id,
        normalizedCitation: "FAR 52.204-21",
        rawExtractedText: "FAR 52.204-21 - Basic Safeguarding.",
        detectedTitle: "Basic Safeguarding",
        confidence: 1,
        locationMetadata: "line 1",
        matchMethod: "exact_library_match",
        clauseLibraryId: "far-52-204-21",
        reviewStatus: "rejected",
        reviewedByUserId: allWorkflowAccess.userId,
        reviewedAt: "2026-06-17T21:19:00Z",
        decisionNote: null,
        decisionReason: "Rejected from contract document extraction results.",
        createdAt: "2026-06-17T21:18:00Z"
      },
      error: null
    });
    attachContractClauseMock.mockResolvedValue({ data: contractClause, error: null });
    removeContractClauseMock.mockResolvedValue({ data: contractClause, error: null });
    createContractDeliverableMock.mockResolvedValue({
      data: {
        ...contractDeliverable,
        id: "66666666-6666-6666-6666-666666666662",
        name: "Final acceptance package",
        description: "Closeout evidence and deliverable package.",
        dueAt: "2026-08-15",
        status: "NotStarted",
        isOverdue: false
      },
      error: null
    });
    updateContractDeliverableMock.mockImplementation((_contractId, _deliverableId, request) =>
      Promise.resolve({
        data: {
          ...contractDeliverable,
          ...request,
          isOverdue: false
        },
        error: null
      })
    );
    updateContractObligationStatusMock.mockImplementation((_contractClauseId, _obligationId, status) =>
      Promise.resolve({
        data: {
          ...obligationDetail,
          statusCode: status
        },
        error: null
      })
    );
    assignContractObligationOwnerMock.mockImplementation((_contractClauseId, _obligationId, request) =>
      Promise.resolve({
        data: {
          ...obligationDetail,
          ownerFunction: request.userId ? "Avery Admin" : request.roleName,
          assignedUserId: request.userId ?? null,
          assignedUserDisplayName: request.userId ? "Avery Admin" : null,
          assignedRoleName: request.roleName ?? null
        },
        error: null
      })
    );
    deleteContractDocumentMock.mockResolvedValue({ data: null, error: null });
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllEnvs();
  });

  it("waits for a validated production workspace before tenant-scoped API loading", async () => {
    vi.stubEnv("DEV", false);
    getSelectedTenantIdMock.mockReturnValue(null);
    getMyTenantWorkspacesMock.mockResolvedValueOnce({
      preferredTenantId: null,
      tenants: [
        {
          membershipId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1",
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          displayName: "Primary workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          membershipStatus: "Active",
          roleName: "Admin",
          lastAccessedAt: null,
          isSelectable: true,
          unavailableReason: null
        },
        {
          membershipId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2",
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2",
          displayName: "Secondary workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          membershipStatus: "Active",
          roleName: "Auditor",
          lastAccessedAt: null,
          isSelectable: true,
          unavailableReason: null
        }
      ]
    });

    render(<App />);

    expect(await screen.findByRole("combobox", { name: "Workspace" })).toHaveValue("");
    expect(getCurrentUserAccessMock).not.toHaveBeenCalled();
    expect(getComplianceOverviewMock).not.toHaveBeenCalled();
  });

  it("lists every tenant and role in the local development testing context", async () => {
    vi.stubEnv("VITE_DEMO_CAPTURE", "false");
    getDevelopmentTestingContextMock.mockResolvedValueOnce({
      tenants: [
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          displayName: "Primary workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          isSelectable: true,
          unavailableReason: null
        },
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2",
          displayName: "Suspended workspace",
          tenantStatus: "Suspended",
          dataHandlingMode: "NoCui",
          isSelectable: false,
          unavailableReason: "The tenant is not operational."
        }
      ],
      personas: [
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          email: "owner@example.test",
          displayName: "Workspace Owner",
          roleName: "Owner"
        },
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          userId: "cccccccc-cccc-cccc-cccc-ccccccccccc2",
          email: "compliance@example.test",
          displayName: "Compliance Manager",
          roleName: "Compliance Manager"
        }
      ],
      roles: ["Owner", "Admin", "Compliance Manager", "Contributor", "Auditor", "Advisor"]
    });
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getComplianceOverviewMock.mockResolvedValueOnce(overview);

    render(<App />);

    const tenantSelector = await screen.findByRole("combobox", { name: "Switch tenant" });
    expect(tenantSelector).toHaveValue("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1");
    expect(
      within(tenantSelector).getByRole("option", { name: "Suspended workspace (Suspended - unavailable)" })
    ).toBeDisabled();

    const roleSelector = screen.getByRole("combobox", { name: "Switch role" });
    expect(roleSelector).toHaveValue("Owner");
    expect(within(roleSelector).getByRole("option", { name: "Auditor" })).toBeEnabled();
    const userSelector = screen.getByRole("combobox", { name: "Switch user" });
    expect(userSelector).toHaveValue("cccccccc-cccc-cccc-cccc-ccccccccccc1");
    expect(within(userSelector).getByRole("option", { name: "Compliance Manager (Compliance Manager)" })).toBeEnabled();
    expect(screen.getByLabelText("Signed-in workspace context")).toHaveTextContent("admin@example.com");
    expect(getDevelopmentTestingContextMock).toHaveBeenCalledTimes(1);
  });

  it("uses the active access tenant for the local development selector when no tenant is stored", async () => {
    vi.stubEnv("VITE_DEMO_CAPTURE", "false");
    getDevelopmentTestingContextMock.mockResolvedValueOnce({
      tenants: [
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb2",
          displayName: "Earlier listed workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          isSelectable: true,
          unavailableReason: null
        },
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          displayName: "Current access workspace",
          tenantStatus: "Active",
          dataHandlingMode: "NoCui",
          isSelectable: true,
          unavailableReason: null
        }
      ],
      personas: [
        {
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          email: "owner@example.test",
          displayName: "Workspace Owner",
          roleName: "Owner"
        }
      ],
      roles: ["Owner", "Admin", "Compliance Manager", "Contributor", "Auditor", "Advisor"]
    });
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getComplianceOverviewMock.mockResolvedValueOnce(overview);

    render(<App />);

    const tenantSelector = await screen.findByRole("combobox", { name: "Switch tenant" });
    expect(tenantSelector).toHaveValue("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1");
    expect(within(tenantSelector).getByRole("option", { name: "Earlier listed workspace (Active)" })).toBeEnabled();
  });

  it("hides capture-unsafe development chrome and raw identifiers only in demo capture mode", async () => {
    vi.stubEnv("DEV", true);
    vi.stubEnv("VITE_DEMO_CAPTURE", "true");
    const captureAccess = {
      ...allWorkflowAccess,
      permissions: [...allWorkflowAccess.permissions, "ManageTenant"]
    };
    const report = {
      id: "33333333-3333-3333-3333-333333333330",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      type: "ComplianceStatus",
      status: "Complete",
      title: "Leadership readiness summary",
      generatedAt: "2026-07-27T21:00:00Z",
      generatedByUserId: allWorkflowAccess.userId,
      disclaimer: reportDisclaimer
    };
    getCurrentUserAccessMock.mockResolvedValueOnce(captureAccess);
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getRecentReportsMock.mockResolvedValueOnce([report]);
    getReportArtifactMock.mockResolvedValueOnce({
      ...report,
      snapshot: {
        totalObligations: 12,
        highRiskObligations: 3,
        overdueTasks: 2,
        cmmcAssessments: 1,
        cmmcControlsImplemented: 2,
        cmmcControlsTotal: 5,
        subcontractorGaps: 1,
        highRiskItems: []
      }
    });
    getAuditLogsMock.mockResolvedValueOnce({
      items: [
        {
          id: "51515151-5151-5151-5151-515151515100",
          tenantId: captureAccess.tenantId,
          actorUserId: captureAccess.userId,
          action: "Updated",
          eventType: "ComplianceTask-Updated",
          classification: null,
          mode: "NoCui",
          result: "succeeded",
          entityType: "ComplianceTask",
          entityId: "16131613-1613-1613-1613-161316131632",
          occurredAt: "2026-07-27T21:00:00Z",
          ipAddress: "203.0.113.10",
          userAgent: "test",
          correlationId: "capture-safe-audit",
          summary: "Remediation ownership was updated.",
          metadata: {}
        }
      ],
      page: 1,
      pageSize: 5,
      totalCount: 1,
      hasNextPage: false,
      hasPreviousPage: false
    });
    const user = userEvent.setup();

    render(<App />);

    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "Switch tenant" })).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Signed-in workspace context")).not.toBeInTheDocument();
    expect(screen.queryByText("admin@example.com")).not.toBeInTheDocument();
    expect(document.querySelector(".workspace-shell")).toHaveClass("workspace-shell--demo-capture");
    expect(getCurrentUserAccessMock).toHaveBeenCalledTimes(1);

    await user.click(screen.getByRole("link", { name: /reports/i }));
    await user.click(await screen.findByTestId("report-card"));
    const reportDetail = within(await screen.findByLabelText("Generated report detail"));
    expect(reportDetail.queryByText(/Report ID/i)).not.toBeInTheDocument();

    await user.click(screen.getByRole("link", { name: /settings/i }));
    expect(await screen.findByTestId("audit-row")).toHaveTextContent("Tenant user");
    expect(screen.queryByLabelText("Actor ID")).not.toBeInTheDocument();
    expect(screen.queryByText(/Tenant ID:/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Demo sandbox seed" })).not.toBeInTheDocument();
    expect(screen.queryByText(/UAT/i)).not.toBeInTheDocument();
  });

  it("TC-3.2.1 lands authenticated users in the workspace dashboard", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);

    render(<App />);

    expect(await screen.findByRole("heading", { name: "Dashboard" })).toBeInTheDocument();
    expect(screen.getByText(overview.productPromise)).toBeInTheDocument();
    expect(screen.getByText("Control coverage", { selector: ".workspace-metric span" })).toBeInTheDocument();
    expect(screen.getByText("72%")).toBeInTheDocument();
    expect(screen.getByText("18 of 25 applicable controls implemented")).toBeInTheDocument();
    expect(screen.getByRole("progressbar", { name: "Applicable control implementation coverage" })).toHaveAttribute("aria-valuenow", "72");
    expect(screen.getByText(/implementation only/i)).toBeInTheDocument();
    expect(screen.getByText("Contract risk")).toBeInTheDocument();
    expect(screen.getByText("4 high-risk obligations")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Dashboard alerts" })).toBeInTheDocument();
    expect(screen.getByText("Overdue POA&M")).toBeInTheDocument();
    expect(screen.getByText(/missing access review evidence/i)).toBeInTheDocument();
    expect(screen.queryByText(/marketing/i)).not.toBeInTheDocument();
    expect(screen.getByRole("navigation", { name: /primary workspace navigation/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Reports" })).toHaveAccessibleDescription(
      "Readiness reports and evidence packages"
    );
    expect(screen.getByText("Readiness reports and evidence packages")).toBeInTheDocument();
    expect(screen.queryByText("Audit-ready exports")).not.toBeInTheDocument();
  });

  it("shows only a current approver's renewal on the dashboard and bell, even when read", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    const alert = { ...notification, category: "evidence_approval", placeholder: "Independent renewal approval required",
      linkUrl: "/app#/settings", sourceType: "Evidence administration", readAt: notification.attemptedAt };
    getNotificationsMock.mockResolvedValue([alert, { ...alert, tenantId: "other", placeholder: "Foreign renewal" },
      { ...alert, userId: "another", placeholder: "Another user's request" }]);
    const user = userEvent.setup();
    render(<App />);
    expect(await screen.findByRole("link", { name: "Review in Settings" })).toHaveAttribute("href", "/app#/settings");
    await user.click(screen.getByLabelText(/^notifications$/i, { selector: "summary" }));
    expect(await screen.findByRole("link", { name: alert.placeholder })).toHaveAttribute("href", "/app#/settings");
    expect(screen.queryByText("Foreign renewal")).toBeNull();
    expect(screen.queryByText("Another user's request")).toBeNull();
    getNotificationsMock.mockResolvedValue([]);
    window.dispatchEvent(new Event("fedril:renewal-changed"));
    await waitFor(() => expect(screen.queryByRole("link", { name: "Review in Settings" })).toBeNull());
  });

  it("rechecks an open Settings panel from both evidence notification links", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([]);
    const alert = { ...notification, category: "evidence_renewal", placeholder: "Portal decision",
      linkUrl: "/app#/settings", sourceType: "Evidence administration", readAt: notification.attemptedAt };
    getNotificationsMock.mockResolvedValue([alert]);
    const policy = { status: "Active", mode: "ApprovedPortal", binding: "A".repeat(64),
      expiresAt: new Date(Date.now() + 3600000).toISOString(), reconfirmationCount: 0,
      canRequest: true, canApprove: false, canSuspend: true, pending: null, history: [] };
    const api = vi.fn();
    for (const revision of [1, 2, 3]) api.mockResolvedValueOnce(Response.json({ ...policy, revision }));
    const previousUrl = window.location.href;
    window.history.replaceState(null, "", "/app");
    vi.stubGlobal("fetch", api);
    try {
      const user = userEvent.setup();
      render(<App />);
      await user.click(await screen.findByRole("link", { name: "Settings" }));
      await user.click(await screen.findByText("Check authorization"));
      await screen.findByText("Active · Revision 1");
      await user.click(screen.getByLabelText(/^notifications$/i, { selector: "summary" }));
      await user.click(await screen.findByRole("link", { name: "Open" }));
      await screen.findByText("Active · Revision 2");
      await user.click(screen.getByRole("link", { name: alert.placeholder }));
      await screen.findByText("Active · Revision 3");
      expect(api).toHaveBeenCalledTimes(3);
    } finally {
      vi.unstubAllGlobals();
      window.history.replaceState(null, "", previousUrl);
    }
  });

  it("TC-16.3 renders assignment notifications and marks them read", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNotificationsMock.mockResolvedValue([notification]);
    const user = userEvent.setup();

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    await user.click(screen.getByLabelText(/notifications, 1 unread/i));

    expect(getNotificationsMock).toHaveBeenCalledTimes(2);

    expect(await screen.findByText("Task 'Assigned notification task' was assigned to you.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Task 'Assigned notification task' was assigned to you." })).toHaveAttribute("href", "/app#/calendar");
    expect(screen.getByRole("link", { name: "Open" })).toHaveAttribute("href", "/app#/calendar");

    await user.click(screen.getByRole("button", { name: /mark notification as read/i }));

    expect(markNotificationReadMock).toHaveBeenCalledWith(notification.id);
    expect(await screen.findByText("0 unread")).toBeInTheDocument();
  });

  it("refreshes assignment notifications when the bell opens", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNotificationsMock
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([notification]);
    const user = userEvent.setup();

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    const notificationSummary = screen
      .getByRole("group")
      .querySelector("summary");
    expect(notificationSummary).not.toBeNull();
    await user.click(notificationSummary as HTMLElement);

    expect(
      await screen.findByText(
        "Task 'Assigned notification task' was assigned to you.",
      ),
    ).toBeInTheDocument();
    expect(getNotificationsMock).toHaveBeenCalledTimes(2);
  });

  it("closes the notification center after an outside click or Escape", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNotificationsMock.mockResolvedValue([notification]);
    const user = userEvent.setup();

    render(<App />);

    const dashboardHeading = await screen.findByRole("heading", { name: "Dashboard" });
    const notificationCenter = screen.getByRole("group");
    const notificationSummary = screen.getByLabelText(/notifications, 1 unread/i);

    await user.click(notificationSummary);
    expect(notificationCenter).toHaveAttribute("open");

    await user.click(dashboardHeading);
    expect(notificationCenter).not.toHaveAttribute("open");

    await user.click(notificationSummary);
    await user.keyboard("{Escape}");
    expect(notificationCenter).not.toHaveAttribute("open");
    expect(notificationSummary).toHaveFocus();
  });

  it("opens legacy workspace notifications inside the authenticated app shell", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNotificationsMock.mockResolvedValue([{ ...notification, linkUrl: "/#/obligations" }]);
    const user = userEvent.setup();

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    await user.click(screen.getByLabelText(/notifications, 1 unread/i));

    expect(screen.getByRole("link", { name: "Open" })).toHaveAttribute("href", "/app#/obligations");
  });

  it("TC-3.2.2 supports keyboard navigation across each visible primary route", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    const user = userEvent.setup();

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    await user.tab();
    expect(screen.getByRole("link", { name: /skip to workspace content/i })).toHaveFocus();

    const routeChecks = [
      ["Profile", "Acme Federal Services"],
      ["Contracts", "No contracts have been added yet"],
      ["Obligations", "Clause library search"],
      ["Calendar", "Calendar agenda"],
      ["Evidence", "No-CUI acknowledgement"],
      ["CMMC", "No CMMC assessment has started yet"],
      ["Subcontractors", "No subcontractors have been added yet"],
      ["Reports", "No reports have been generated yet"],
      ["Settings", "Team members"]
    ];

    for (const [linkName, expectedText] of routeChecks) {
      const link = screen.getByRole("link", { name: new RegExp(linkName, "i") });
      link.focus();
      expect(link).toHaveFocus();
      await user.keyboard("{Enter}");
      expect(await screen.findByText(expectedText)).toBeInTheDocument();
      expect(link).toHaveAttribute("aria-current", "page");
    }
  });

  it("shows Contributor self-service notification preferences without tenant administration controls", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce({
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc3",
      userEmail: "contributor@example.com",
      roles: ["Contributor"],
      permissions: [
        "ViewCompanyProfile",
        "ViewContracts",
        "ViewObligations",
        "ViewTasks",
        "ManageTasks",
        "ViewEvidence",
        "ManageEvidence",
        "ViewCmmc",
        "ViewSubcontractors",
        "ViewReports"
      ],
      rolePermissionMatrix: {}
    });
    getNotificationPreferencesMock.mockResolvedValueOnce({
      id: "16161616-1616-1616-1616-161616161617",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc3",
      roleName: "Contributor",
      assignmentNotificationsEnabled: true,
      dueSoonNotificationsEnabled: true,
      overdueNotificationsEnabled: true,
      evidenceRequestNotificationsEnabled: true,
      certificationRenewalNotificationsEnabled: true,
      cmmcAffirmationNotificationsEnabled: true,
      createdAt: "2026-06-15T14:00:00Z",
      updatedAt: null
    });
    const user = userEvent.setup();

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    const settingsLink = screen.getByRole("link", { name: "Settings" });
    expect(settingsLink).toBeInTheDocument();
    await user.click(settingsLink);

    expect(await screen.findByRole("heading", { name: "Preferences and reminder runs" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Team members" })).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Data handling mode" })).not.toBeInTheDocument();
  });

  it("TC-7.1.2 and TC-7.1.3 renders and saves the company profile form", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /profile/i }));
    expect(await screen.findByDisplayValue("Acme Federal Services")).toBeInTheDocument();
    expect(screen.getByText("100%")).toBeInTheDocument();

    const legalEntity = screen.getByLabelText("Legal entity");
    await user.clear(legalEntity);
    await user.type(legalEntity, "Acme Federal Services Updated");
    await user.click(screen.getByRole("button", { name: /add naics/i }));
    const codeInputs = screen.getAllByLabelText("Code");
    const titleInputs = screen.getAllByLabelText("Title");
    const basisInputs = screen.getAllByLabelText("Size basis");
    const statusInputs = screen.getAllByLabelText("Status");
    await user.type(codeInputs[1], "541511");
    await user.type(titleInputs[1], "Custom Computer Programming Services");
    await user.type(basisInputs[1], "$34M");
    await user.selectOptions(statusInputs[1], "true");
    await user.click(screen.getByRole("button", { name: /save draft/i }));

    expect(saveCompanyProfileMock).toHaveBeenCalledWith(
      expect.objectContaining({
        legalEntityName: "Acme Federal Services Updated",
        completeProfile: false,
        naicsCodes: expect.arrayContaining([
          expect.objectContaining({ code: "541330", qualifiesAsSmall: true, sizeStandard: "$25.5M" }),
          expect.objectContaining({ code: "541511", qualifiesAsSmall: true, sizeStandard: "$34M" })
        ])
      })
    );
    expect(await screen.findByText("Draft saved.")).toBeInTheDocument();
    expect(screen.getByText("62%")).toBeInTheDocument();
    expect(screen.queryByText(/UEI is required before profile completion/i)).not.toBeInTheDocument();
  });

  it("UAT-P02 shows completion validation only after Complete profile is attempted", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    saveCompanyProfileMock.mockResolvedValueOnce({
      data: null,
      error:
        "Company profile is missing required completion fields.",
      errorSummary: "Company profile is missing required completion fields. Correlation ID: profile-validation-correlation.",
      errors: {
        uei: ["UEI is required before profile completion."],
        cageCode: ["CAGE code is required before profile completion."],
        samRegistrationExpiresAt: ["SAM expiration date is required before profile completion."],
        naicsCodes: ["At least one NAICS code is required before profile completion."],
        contractorRole: ["Contractor role is required before profile completion."],
        productsAndServices: ["Products and services are required before profile completion."],
        employeeRange: ["Employee range is required before profile completion."],
        revenueRange: ["Revenue range is required before profile completion."],
        locations: ["At least one location is required before profile completion."],
        "itEnvironment.description": ["IT environment summary is required before profile completion."],
        dataHandlingPosture: ["FCI/CUI posture is required before profile completion."]
      }
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /profile/i }));
    await user.clear(await screen.findByLabelText("UEI"));
    await user.clear(screen.getByLabelText("CAGE"));
    await user.clear(screen.getByLabelText("SAM expires"));
    await user.click(screen.getByRole("button", { name: /complete profile/i }));

    expect(saveCompanyProfileMock).toHaveBeenCalledWith(expect.objectContaining({ completeProfile: true }));
    expect(await screen.findByText(/UEI is required before profile completion/i)).toBeInTheDocument();
    expect(screen.getAllByText(/UEI is required before profile completion/i)).toHaveLength(1);
    expect(screen.getByText(/Company profile is missing required completion fields.*profile-validation-correlation/i)).toBeInTheDocument();
    expect(screen.getByText("uei")).toBeInTheDocument();
    expect(screen.getByText("cageCode")).toBeInTheDocument();
    expect(screen.getByText("samRegistrationExpiresAt")).toBeInTheDocument();
    expect(screen.getByLabelText("UEI")).toHaveAttribute("aria-invalid", "true");
    expect(screen.getByLabelText("UEI")).toHaveAttribute("aria-required", "true");
    expect(screen.getByLabelText("UEI")).toHaveAccessibleDescription("UEI is required before profile completion.");
    expect(screen.getByLabelText("CAGE")).toHaveAttribute("aria-invalid", "true");
    expect(screen.getByLabelText("SAM expires")).toHaveAttribute("aria-invalid", "true");
    for (const label of [
      "Role",
      "Code",
      "Products and services",
      "Employees",
      "Revenue",
      "Location",
      "IT summary",
      "FCI/CUI posture"
    ]) {
      expect(screen.getByLabelText(label)).toHaveAttribute("aria-invalid", "true");
      expect(screen.getByLabelText(label)).toHaveAttribute("aria-required", "true");
    }
    expect(screen.queryByText("Draft saved.")).not.toBeInTheDocument();
  });

  it("UAT-P03 completes the synthetic company profile from Draft 8% to Complete 100%", async () => {
    const draftProfile = {
      ...profile,
      legalEntityName: "Blue Ridge Federal Support LLC",
      doingBusinessAs: "Blue Ridge Support",
      uei: null,
      cageCode: null,
      samRegistrationExpiresAt: null,
      naicsCodes: [],
      certifications: [],
      agencyCustomers: [],
      contractorRole: "Unknown",
      productsAndServices: "",
      employeeRange: "Unknown",
      revenueRange: "Unknown",
      locations: [],
      itEnvironment: {
        description: "",
        usesExternalServiceProvider: false,
        externalServiceProviderName: null,
        keySystems: []
      },
      dataHandlingPosture: "Unknown",
      completionPercentage: 8,
      isComplete: false,
      validationErrors: {}
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getCompanyProfileMock.mockResolvedValueOnce(draftProfile);
    saveCompanyProfileMock.mockImplementationOnce((request) =>
      Promise.resolve({
        data: {
          ...draftProfile,
          ...request,
          id: draftProfile.id,
          tenantId: draftProfile.tenantId,
          completionPercentage: 100,
          isComplete: true,
          validationErrors: {},
          createdAt: draftProfile.createdAt,
          updatedAt: "2026-08-04T21:00:00Z"
        },
        error: null
      })
    );
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /profile/i }));
    expect(await screen.findByText("8%")).toBeInTheDocument();
    await user.type(screen.getByLabelText("UEI"), "UAT123ABC456");
    await user.type(screen.getByLabelText("CAGE"), "7UAT1");
    await user.type(screen.getByLabelText("SAM expires"), "2027-07-31");
    await user.selectOptions(screen.getByLabelText("Role"), "Subcontractor");
    await user.type(screen.getByLabelText("Agency customers"), "DHS synthetic UAT customer");
    await user.type(screen.getByLabelText("Code"), "541512");
    await user.type(screen.getByLabelText("Title"), "Computer Systems Design Services");
    await user.type(screen.getByLabelText("Size basis"), "UAT synthetic value - not an SBA determination");
    await user.selectOptions(screen.getByLabelText("Status"), "true");
    await user.type(screen.getByLabelText("Products and services"), "Synthetic non-CUI help desk and compliance support services.");
    await user.selectOptions(screen.getByLabelText("Employees"), "Small");
    await user.selectOptions(screen.getByLabelText("Revenue"), "Small");
    await user.type(screen.getByLabelText("Location"), "UAT Headquarters");
    await user.type(screen.getByLabelText("Street"), "100 Test Plaza");
    await user.type(screen.getByLabelText("City"), "Arlington");
    await user.type(screen.getByLabelText("State"), "VA");
    await user.type(screen.getByLabelText("Postal code"), "22201");
    await user.type(screen.getByLabelText("IT summary"), "Synthetic Microsoft 365 and managed endpoint environment used only for No-CUI UAT.");
    await user.selectOptions(screen.getByLabelText("FCI/CUI posture"), "FciOnly");
    await user.type(screen.getByLabelText("Key systems"), "Microsoft 365, synthetic help desk");
    await user.click(screen.getByRole("button", { name: /complete profile/i }));

    expect(saveCompanyProfileMock).toHaveBeenCalledWith(
      expect.objectContaining({
        legalEntityName: "Blue Ridge Federal Support LLC",
        uei: "UAT123ABC456",
        cageCode: "7UAT1",
        samRegistrationExpiresAt: "2027-07-31",
        completeProfile: true,
        naicsCodes: [
          expect.objectContaining({
            code: "541512",
            title: "Computer Systems Design Services",
            isPrimary: true,
            sizeStandard: "UAT synthetic value - not an SBA determination",
            qualifiesAsSmall: true
          })
        ],
        locations: [
          expect.objectContaining({
            name: "UAT Headquarters",
            street1: "100 Test Plaza",
            city: "Arlington",
            stateOrProvince: "VA",
            postalCode: "22201"
          })
        ],
        dataHandlingPosture: "FciOnly"
      })
    );
    expect(await screen.findByText("Profile complete.")).toBeInTheDocument();
    expect(screen.getByText("Complete")).toBeInTheDocument();
    expect(screen.getByText("100%")).toBeInTheDocument();
  }, 15_000);

  it("TC-7.3.1 submits company certification rows from the profile form", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /profile/i }));
    await user.selectOptions(screen.getByLabelText("Type"), "Wosb");
    await user.selectOptions(screen.getByLabelText("Certification status"), "Active");
    await user.type(screen.getByLabelText("Issuer"), "SBA");
    await user.type(screen.getByLabelText("Effective"), "2026-01-01");
    await user.type(screen.getByLabelText("Expires"), "2026-08-15");
    await user.type(screen.getByLabelText("Reference"), "WOSB-2026");
    await user.click(screen.getByRole("button", { name: /save draft/i }));

    expect(saveCompanyProfileMock).toHaveBeenCalledWith(
      expect.objectContaining({
        completeProfile: false,
        certifications: [
          expect.objectContaining({
            type: "Wosb",
            status: "Active",
            issuer: "SBA",
            effectiveAt: "2026-01-01",
            expiresAt: "2026-08-15",
            referenceNumber: "WOSB-2026"
          })
        ]
      })
    );
  });

  it("TC-8.1.1 and TC-8.1.3 renders contract detail and submits a new contract", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    expect(await screen.findByRole("heading", { name: "W15QKN-26-C-0001" })).toBeInTheDocument();
    expect(screen.getByText("88888888-8888-8888-8888-888888888881")).toBeInTheDocument();
    expect(screen.getByText("2026-07-01 to 2027-06-30")).toBeInTheDocument();
    expect(screen.getByText("FciOnly")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /new contract/i }));
    await user.type(screen.getByLabelText("Contract number"), "FA8750-26-F-0002");
    await user.type(screen.getByLabelText("Title"), "Cybersecurity support services");
    await user.type(screen.getByLabelText("Agency or prime"), "Department of the Air Force");
    await user.selectOptions(screen.getByLabelText("Contract type"), "TimeAndMaterials");
    await user.selectOptions(screen.getByLabelText("Status"), "Draft");
    await user.type(screen.getByLabelText("Awarded"), "2026-06-15");
    await user.type(screen.getByLabelText("Start"), "2026-07-01");
    await user.type(screen.getByLabelText("End"), "2027-06-30");
    await user.type(screen.getByLabelText("Place of performance"), "Dayton, OH");
    await user.type(screen.getByLabelText("Description"), "No-CUI contract intake record.");
    await user.click(screen.getByRole("button", { name: /create contract/i }));

    expect(createContractMock).toHaveBeenCalledWith(
      expect.objectContaining({
        contractNumber: "FA8750-26-F-0002",
        title: "Cybersecurity support services",
        agencyOrPrimeName: "Department of the Air Force",
        kind: "TimeAndMaterials",
        status: "Draft",
        dataHandlingPosture: "FciOnly"
      })
    );
    expect(await screen.findByText("Contract created.")).toBeInTheDocument();
  });

  it("TC-8.2.1 disables contract document upload before No-CUI acknowledgement", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));

    expect(screen.getByLabelText("Document type")).toBeDisabled();
    expect(screen.getByLabelText("Contract document classification")).toBeDisabled();
    expect(await screen.findByLabelText("Contract document")).toBeDisabled();
    expect(screen.getByText(/No-CUI acknowledgement is required before contract document upload/i)).toBeInTheDocument();
  });

  it("shows and saves the required No-CUI acknowledgement in the contract workflow", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    acknowledgeNoCuiNoticeMock.mockResolvedValueOnce({
      data: {
        isAcknowledged: true,
        noticeVersion: "no-cui-mvp-v1",
        noticeCopy:
          "The FeDril MVP is compliance management only and is not ready to store CUI. Do not upload CUI, classified information, ITAR/export-controlled technical data, SSNs, payroll, bank or tax details, protected medical or disability data, passwords, secrets, private keys, unrestricted security logs, or other prohibited sensitive content.",
        tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
        acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
        acknowledgedAt: "2026-06-14T12:00:00Z"
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));

    expect(await screen.findByText("Required before")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "contract or evidence work" })).toBeInTheDocument();
    expect(screen.getByText("No-CUI acknowledgement")).toBeInTheDocument();
    expect(screen.getByText("I will not upload, paste, import, or attach real CUI.")).toBeInTheDocument();
    expect(
      screen.getByText(
        "I will not upload classified information, ITAR/export-controlled data, credentials, payroll records, SSNs, health data, or sensitive incident details."
      )
    ).toBeInTheDocument();
    expect(screen.getByText("I will use synthetic, redacted, or non-sensitive data during the pilot.")).toBeInTheDocument();
    expect(
      screen.getByText("I understand FeDril reports are workflow guidance, not legal advice or certification decisions.")
    ).toBeInTheDocument();

    const acknowledgeButton = screen.getByRole("button", { name: /i acknowledge the no-cui upload limitation/i });
    expect(acknowledgeButton).toBeDisabled();
    await user.click(screen.getByRole("checkbox", { name: "I will not upload, paste, import, or attach real CUI." }));
    await user.click(
      screen.getByRole("checkbox", {
        name: "I will not upload classified information, ITAR/export-controlled data, credentials, payroll records, SSNs, health data, or sensitive incident details."
      })
    );
    await user.click(screen.getByRole("checkbox", { name: "I will use synthetic, redacted, or non-sensitive data during the pilot." }));
    await user.click(
      screen.getByRole("checkbox", {
        name: "I understand FeDril reports are workflow guidance, not legal advice or certification decisions."
      })
    );
    expect(acknowledgeButton).toBeEnabled();
    await user.click(acknowledgeButton);

    expect(acknowledgeNoCuiNoticeMock).toHaveBeenCalledWith("no-cui-mvp-v1");
    expect(await screen.findByText("Acknowledgement saved.")).toBeInTheDocument();
  });

  it("shows the API problem detail when No-CUI acknowledgement fails", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    acknowledgeNoCuiNoticeMock.mockResolvedValueOnce({
      data: null,
      error: "Object storage configuration is unavailable. Correlation ID: test-correlation-id."
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    await user.click(screen.getByRole("checkbox", { name: "I will not upload, paste, import, or attach real CUI." }));
    await user.click(
      screen.getByRole("checkbox", {
        name: "I will not upload classified information, ITAR/export-controlled data, credentials, payroll records, SSNs, health data, or sensitive incident details."
      })
    );
    await user.click(screen.getByRole("checkbox", { name: "I will use synthetic, redacted, or non-sensitive data during the pilot." }));
    await user.click(
      screen.getByRole("checkbox", {
        name: "I understand FeDril reports are workflow guidance, not legal advice or certification decisions."
      })
    );
    await user.click(screen.getByRole("button", { name: /i acknowledge the no-cui upload limitation/i }));

    expect(
      await screen.findByText("Object storage configuration is unavailable. Correlation ID: test-correlation-id.")
    ).toBeInTheDocument();
  });

  it("TC-8.2.1 and TC-8.2.2 gates contract document upload on No-CUI acknowledgement", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNoCuiAcknowledgementStatusMock.mockResolvedValueOnce({
      isAcknowledged: true,
      noticeVersion: "no-cui-mvp-v1",
      noticeCopy: "No-CUI only.",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      acknowledgedAt: "2026-06-15T12:00:00Z"
    });
    getContractsMock.mockResolvedValueOnce([contract]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    const fileInput = await screen.findByLabelText("Contract document");
    expect(fileInput).toBeEnabled();
    await user.upload(fileInput, new File(["source"], "sow.pdf", { type: "application/pdf" }));
    expect(screen.getByRole("button", { name: /upload document/i })).toBeDisabled();
    await user.selectOptions(screen.getByLabelText("Contract document classification"), "Unclassified");
    await user.click(
      screen.getByRole("checkbox", {
        name: /I confirm this file does not contain CUI, classified information, export-controlled data/i
      })
    );
    await user.click(screen.getByRole("button", { name: /upload document/i }));

    expect(createContractDocumentMock).toHaveBeenCalledWith(
      contract.id,
      "Contract",
      expect.objectContaining({ name: "sow.pdf", type: "application/pdf" }),
      "Unclassified",
      true
    );
    expect(await screen.findByText(/Document uploaded/i)).toBeInTheDocument();
  });

  it("TC-18.1 starts clause extraction from contract document metadata", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNoCuiAcknowledgementStatusMock.mockResolvedValueOnce({
      isAcknowledged: true,
      noticeVersion: "no-cui-mvp-v1",
      noticeCopy: "No-CUI only.",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      acknowledgedAt: "2026-06-15T12:00:00Z"
    });
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractDocumentsMock.mockResolvedValueOnce([
      {
        ...contractDocument,
        fileName: "contract.txt",
        contentType: "text/plain",
        storageUri: `contracts/${contract.id}/contract.txt`,
        malwareScanStatus: "clean"
      }
    ]);
    getContractDocumentExtractionResultsMock
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce({
        contractId: contract.id,
        sourceDocumentId: contractDocument.id,
        latestJobStatus: "Completed",
        failureReason: null,
        candidateCount: 1,
        candidates: []
      });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    const extractionButton =await screen.findByRole("button", { name: /start extraction/i });
    expect(extractionButton).toBeDisabled();
    await user.click(extractionButton);

    expect(startContractDocumentExtractionMock).not.toHaveBeenCalled();
    expect(
      screen.getByText(
        /Select and confirm the workflow classification above before starting extraction/i,
      ),
    ).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Workflow classification"), "Unclassified");
    expect(extractionButton).toBeEnabled();await user.click(extractionButton);
    expect(startContractDocumentExtractionMock).toHaveBeenCalledWith(contract.id, contractDocument.id, "Unclassified");
    expect(await screen.findByText(/Extraction job queued with status Queued/i)).toBeInTheDocument();
    expect(screen.getByText(/Extraction Queued/i)).toBeInTheDocument();
    expect(await screen.findByText(/Extraction completed with 1 clause candidate/i, {}, { timeout: 2500 })).toBeInTheDocument();
  });

  it("TC-18.3 shows extraction results and accepts matched candidates", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNoCuiAcknowledgementStatusMock.mockResolvedValueOnce({
      isAcknowledged: true,
      noticeVersion: "no-cui-mvp-v1",
      noticeCopy: "No-CUI only.",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      acknowledgedAt: "2026-06-15T12:00:00Z"
    });
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractDocumentsMock.mockResolvedValueOnce([contractDocument]);
    getContractDocumentExtractionResultsMock.mockResolvedValueOnce({
      contractId: contract.id,
      sourceDocumentId: contractDocument.id,
      latestJobStatus: "Completed",
      failureReason: null,
      candidateCount: 1,
      candidates: [
        {
          id: "18381838-1838-1838-1838-1838183818a1",
          tenantId: contract.tenantId,
          extractionJobId: "18181818-1818-1818-1818-1818181818a1",
          sourceDocumentId: contractDocument.id,
          normalizedCitation: "FAR 52.204-21",
          rawExtractedText: "FAR 52.204-21 - Basic Safeguarding.",
          detectedTitle: "Basic Safeguarding",
          confidence: 1,
          locationMetadata: "line 1",
          matchMethod: "exact_library_match",
          clauseLibraryId: "far-52-204-21",
          reviewStatus: "pending_review",
          reviewedByUserId: null,
          reviewedAt: null,
          decisionNote: null,
          decisionReason: null,
          createdAt: "2026-06-17T21:18:00Z"
        }
      ]
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    expect(screen.getByRole("combobox", { name: /clause candidate review status/i })).toHaveValue("all");
    expect(await screen.findByText("FAR 52.204-21")).toBeInTheDocument();
    expect(screen.getByText(/100% · exact_library_match · pending_review · line 1/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Clarify" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "Supersede" })).toBeEnabled();
    await user.click(screen.getByRole("button", { name: "Accept" }));

    expect(acceptClauseCandidateMock).toHaveBeenCalledWith(
      contract.id,
      contractDocument.id,
      "18381838-1838-1838-1838-1838183818a1",
      expect.objectContaining({ clauseLibraryId: "far-52-204-21" })
    );
    expect(await screen.findByText(/Candidate accepted/i)).toBeInTheDocument();
  });

  it("TC-18.3 exposes and saves the candidate edit form", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getNoCuiAcknowledgementStatusMock.mockResolvedValueOnce({
      isAcknowledged: true,
      noticeVersion: "no-cui-mvp-v1",
      noticeCopy: "No-CUI only.",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      acknowledgedAt: "2026-06-15T12:00:00Z",
    });
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractDocumentsMock.mockResolvedValueOnce([contractDocument]);
    getContractDocumentExtractionResultsMock.mockResolvedValueOnce({
      contractId: contract.id,
      sourceDocumentId: contractDocument.id,
      latestJobStatus: "Completed",
      failureReason: null,
      candidateCount: 1,
      candidates: [
        {
          id: "18381838-1838-1838-1838-1838183818a1",
          tenantId: contract.tenantId,
          extractionJobId: "18181818-1818-1818-1818-1818181818a1",
          sourceDocumentId: contractDocument.id,
          normalizedCitation: "FAR 52.204-21",
          rawExtractedText: "FAR 52.204-21 - Basic Safeguarding.",
          detectedTitle: "Basic Safeguarding",
          confidence: 1,
          locationMetadata: "line 1",
          matchMethod: "exact_library_match",
          clauseLibraryId: "far-52-204-21",
          reviewStatus: "pending_review",
          reviewedByUserId: null,
          reviewedAt: null,
          decisionNote: null,
          decisionReason: null,
          createdAt: "2026-06-17T21:18:00Z",
        },
      ],
    });
    editClauseCandidateMock.mockResolvedValueOnce({
      data: {
        id: "18381838-1838-1838-1838-1838183818a1",
        tenantId: contract.tenantId,
        extractionJobId: "18181818-1818-1818-1818-1818181818a1",
        sourceDocumentId: contractDocument.id,
        normalizedCitation: "FAR 52.204-21 synthetic correction",
        rawExtractedText: "FAR 52.204-21 - Basic Safeguarding.",
        detectedTitle: "Basic Safeguarding",
        confidence: 1,
        locationMetadata: "line 1",
        matchMethod: "exact_library_match",
        clauseLibraryId: "far-52-204-21",
        reviewStatus: "edited",
        reviewedByUserId: null,
        reviewedAt: null,
        decisionNote: null,
        decisionReason: null,
        createdAt: "2026-06-17T21:18:00Z",
      },
      error: null,
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    await user.click(await screen.findByRole("button", { name: "Edit" }));
    const citation = screen.getByRole("textbox", {
      name: /Normalized citation for FAR 52.204-21/i,
    });
    await user.clear(citation);
    await user.type(citation, "FAR 52.204-21 synthetic correction");
    await user.click(screen.getByRole("button", { name: "Save candidate" }));

    expect(editClauseCandidateMock).toHaveBeenCalledWith(
      contract.id,
      contractDocument.id,
      "18381838-1838-1838-1838-1838183818a1",
      {
        normalizedCitation: "FAR 52.204-21 synthetic correction",
        clauseLibraryId: "far-52-204-21",
      },
    );
    expect(await screen.findByText(/Candidate edited/i)).toBeInTheDocument();
    expect(
      await screen.findByText("FAR 52.204-21 synthetic correction")).toBeInTheDocument();
  });

  it("TC-8.3.1, TC-8.3.3, and TC-8.3.4 manages contract deliverables", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractDeliverablesMock.mockResolvedValueOnce([contractDeliverable]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));

    expect(await screen.findByText("Monthly status report")).toBeInTheDocument();
    expect(screen.getByText(/Contracts . 2026-06-01 . Overdue/i)).toBeInTheDocument();

    await user.type(screen.getByLabelText("Name"), "Final acceptance package");
    const deliverableOwnerSelect = screen.getByLabelText("Owner");
    expect(within(deliverableOwnerSelect).getByRole("option", { name: "Contracts" })).toBeInTheDocument();
    expect(within(deliverableOwnerSelect).getByRole("option", { name: "Compliance" })).toBeInTheDocument();
    await user.selectOptions(deliverableOwnerSelect, "Compliance");
    await user.type(screen.getByLabelText("Due date"), "2026-08-15");
    await user.type(screen.getByLabelText("Deliverable description"), "Closeout evidence and deliverable package.");
    await user.click(screen.getByRole("button", { name: /add deliverable/i }));

    expect(createContractDeliverableMock).toHaveBeenCalledWith(
      contract.id,
      expect.objectContaining({
        name: "Final acceptance package",
        ownerFunction: "Compliance",
        dueAt: "2026-08-15",
        status: "NotStarted"
      })
    );
    expect(await screen.findByText(/Deliverable added to the contract calendar/i)).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText("Status for Monthly status report"), "Submitted");

    expect(updateContractDeliverableMock).toHaveBeenCalledWith(
      contract.id,
      contractDeliverable.id,
      expect.objectContaining({
        name: contractDeliverable.name,
        status: "Submitted"
      })
    );
  });

  it("TC-9.2.1 and TC-9.2.3 attaches and removes contract clauses with reasons", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractClausesMock.mockResolvedValueOnce([contractClause]);
    attachContractClauseMock.mockResolvedValueOnce({
      data: {
        ...contractClause,
        id: "55555555-5555-5555-5555-555555555552",
        clauseLibraryId: "far-52-204-21",
        clauseNumber: "52.204-21",
        title: "Basic Safeguarding"
      },
      error: null
    });
    generateContractClauseObligationsMock.mockResolvedValueOnce({
      data: {
        contractClauseId: contractClause.id,
        obligationIds: ["obligation-fci-safeguards"],
        tasksCreated: 0
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    expect(await screen.findByText("Prohibition on a ByteDance Covered Application")).toBeInTheDocument();
    const attachedClause = screen.getByText("Prohibition on a ByteDance Covered Application").closest("article");
    expect(attachedClause).not.toBeNull();
    expect(within(attachedClause as HTMLElement).getByText("Published")).toBeInTheDocument();
    expect(within(attachedClause as HTMLElement).getByText("High")).toBeInTheDocument();
    expect(within(attachedClause as HTMLElement).getByText("2026-06-03")).toBeInTheDocument();
    expect(within(attachedClause as HTMLElement).getByText("2027-06-03")).toBeInTheDocument();
    expect(within(attachedClause as HTMLElement).getByText("Published review complete")).toBeInTheDocument();
    expect(within(attachedClause as HTMLElement).getByText("flowdown.pdf section 4")).toBeInTheDocument();

    await user.type(screen.getByLabelText("Published clause"), "52.204.21");
    await user.type(screen.getByLabelText("Attachment reason"), "Required by award package.");
    await user.type(screen.getByLabelText("Source document reference"), "contract.pdf section 12");
    await user.click(screen.getByRole("button", { name: /attach clause/i }));

    expect(attachContractClauseMock).toHaveBeenCalledWith(
      contract.id,
      expect.objectContaining({
        clauseLibraryId: "52.204.21",
        attachmentReason: "Required by award package.",
        sourceDocumentReference: "contract.pdf section 12"
      })
    );
    expect(await screen.findByText("Clause attached to contract.")).toBeInTheDocument();
    expect(screen.getByLabelText("Published clause")).toHaveValue("");

    await user.click(screen.getByRole("button", { name: "Generate obligations for 52.204-27" }));
    expect(generateContractClauseObligationsMock).toHaveBeenCalledWith(contract.id, contractClause.id);
    expect(getContractObligationsMock).toHaveBeenCalledTimes(2);
    expect(
      within(attachedClause as HTMLElement).getByText(
        "1 obligation is available for this contract. No duplicate task was created; the Obligations work queue was refreshed.")).toBeInTheDocument();

    const removalReason = screen.getByLabelText("Removal reason for 52.204-27");
    await user.type(removalReason, "Removed from revised flow-down.");
    const removalForm = removalReason.closest("form");
    expect(removalForm).not.toBeNull();
    await user.click(within(removalForm as HTMLElement).getByRole("button", { name: /remove/i }));

    expect(removeContractClauseMock).toHaveBeenCalledWith(contract.id, contractClause.id, {
      reason: "Removed from revised flow-down."
    });
    expect(await screen.findByText("Clause removed from contract.")).toBeInTheDocument();
  });

  it("preserves clause attachment values when the API rejects the reference", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractClausesMock.mockResolvedValueOnce([]);
    attachContractClauseMock.mockResolvedValueOnce({
      data: null,
      error: "Published clause reference was not found."
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /contracts/i }));
    await user.type(screen.getByLabelText("Published clause"), "52.204.99");
    await user.type(screen.getByLabelText("Attachment reason"), "Required by award package.");
    await user.type(screen.getByLabelText("Source document reference"), "contract.pdf section 12");
    await user.click(screen.getByRole("button", { name: /attach clause/i }));

    expect(await screen.findByText("Published clause reference was not found.")).toBeInTheDocument();
    expect(screen.getByLabelText("Published clause")).toHaveValue("52.204.99");
    expect(screen.getByLabelText("Attachment reason")).toHaveValue("Required by award package.");
    expect(screen.getByLabelText("Source document reference")).toHaveValue("contract.pdf section 12");
  });

  it("TC-9.1.1 and TC-9.1.3 searches published clauses and shows source metadata", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    searchClauseLibraryMock.mockResolvedValueOnce([clauseLibraryItem]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.type(screen.getByLabelText("Clause search"), "52.204-27");
    await user.selectOptions(screen.getByLabelText("Category"), "ByteDance");
    await user.click(screen.getByRole("button", { name: /search clauses/i }));

    expect(searchClauseLibraryMock).toHaveBeenCalledWith({
      query: "52.204-27",
      category: "ByteDance"
    });
    expect(await screen.findByText("Prohibition on a ByteDance Covered Application")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "https://www.acquisition.gov/far/52.204-27" })).toHaveAttribute(
      "href",
      "https://www.acquisition.gov/far/52.204-27"
    );
    const clauseResult = screen.getByText("Prohibition on a ByteDance Covered Application").closest("article");
    expect(clauseResult).not.toBeNull();
    expect(within(clauseResult as HTMLElement).getByText("far-52-204-27")).toBeInTheDocument();
    expect(within(clauseResult as HTMLElement).getByText("High")).toBeInTheDocument();
    expect(within(clauseResult as HTMLElement).getByText("Published")).toBeInTheDocument();
    expect(within(clauseResult as HTMLElement).getByText("2026-06-03")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /select clause/i }));

    expect(screen.getByText("Selected 52.204-27")).toBeInTheDocument();
  });

  it("retains sequential UAT clause searches and keeps published clauses selectable", async () => {
    const clause21 = {
      ...clauseLibraryItem,
      id: "far-52-204-21",
      source: "FAR 52.204-21",
      number: "52.204-21",
      title: "Basic Safeguarding of Covered Contractor Information Systems",
      category: "FAR",
      sourceUrl: "https://www.acquisition.gov/far/52.204-21"
    };
    const clause25 = {
      ...clauseLibraryItem,
      id: "far-52-204-25",
      source: "FAR 52.204-25",
      number: "52.204-25",
      title: "Prohibition on Certain Telecommunications and Video Surveillance Services or Equipment",
      category: "Telecom",
      sourceUrl: "https://www.acquisition.gov/far/52.204-25"
    };

    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    searchClauseLibraryMock
      .mockResolvedValueOnce([clause21])
      .mockResolvedValueOnce([clause25])
      .mockResolvedValueOnce([clauseLibraryItem]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    const searchInput = screen.getByLabelText("Clause search");
    const searchButton = screen.getByRole("button", { name: /search clauses/i });

    await user.type(searchInput, "52.204-21");
    await user.click(searchButton);
    expect(await screen.findByText(clause21.title)).toBeInTheDocument();

    await user.clear(searchInput);
    await user.type(searchInput, "52.204-25");
    await user.click(searchButton);
    expect(await screen.findByText(clause25.title)).toBeInTheDocument();

    await user.clear(searchInput);
    await user.type(searchInput, "52.204-27");
    await user.click(searchButton);
    expect(await screen.findByText(clauseLibraryItem.title)).toBeInTheDocument();

    expect(screen.getByText(clause21.title)).toBeInTheDocument();
    expect(screen.getByText(clause25.title)).toBeInTheDocument();
    expect(screen.getByText(clauseLibraryItem.title)).toBeInTheDocument();
    [clause21, clause25, clauseLibraryItem].forEach((clause) => {
      const result = screen.getByText(clause.title).closest("article");
      expect(result).not.toBeNull();
      expect(within(result as HTMLElement).getByText("High")).toBeInTheDocument();
      expect(within(result as HTMLElement).getByText("Published")).toBeInTheDocument();
    });

    const selectButtons = screen.getAllByRole("button", { name: "Select clause" });
    expect(selectButtons).toHaveLength(3);
    selectButtons.forEach((button) => expect(button).toBeEnabled());

    await user.click(selectButtons[0]);
    expect(screen.getByText("Selected 52.204-21")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Selected" })).toHaveAttribute("aria-pressed", "true");
  });

  it("TC-10.1.2 and TC-10.1.3 filters the obligation work queue and highlights priority items", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    expect(await screen.findByText("Obligation work queue")).toBeInTheDocument();
    expect(screen.getByText("Apply FCI safeguards")).toBeInTheDocument();
    expect(screen.getByTestId("obligation-card")).toHaveTextContent("Apply FCI safeguards");
    expect(screen.getByLabelText("High risk obligation")).toBeInTheDocument();
    expect(screen.getByLabelText("Overdue obligation")).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText("Contract"), contract.id);
    await user.selectOptions(screen.getByLabelText("Risk"), "High");
    const ownerFilter =screen.getByLabelText("Owner");
    expect(ownerFilter.tagName).toBe("SELECT");
    await user.selectOptions(ownerFilter, "IT/security");
    await user.selectOptions(screen.getByLabelText("Status"), "Open");
    await user.selectOptions(screen.getByLabelText("Module"), "Cybersecurity");
    await user.selectOptions(screen.getByLabelText("Due date"), "overdue");
    await user.type(screen.getByLabelText("Source"), "52.204-21");
    await user.click(screen.getByRole("button", { name: /apply filters/i }));

    expect(getContractObligationsMock).toHaveBeenLastCalledWith({
      contractId: contract.id,
      riskLevel: "High",
      owner: "IT/security",
      status: "Open",
      module: "Cybersecurity",
      dueDate: "overdue",
      source: "52.204-21"
    });
    expect(await screen.findByText("1 tenant-scoped obligations matched.")).toBeInTheDocument();
    expect(ownerFilter).toHaveValue("IT/security");
    expect(
      within(ownerFilter).getByRole("option", { name: "Security" }),
    ).toBeInTheDocument();
    expect(
      within(ownerFilter).getByRole("option", { name: "All owners" }),
    ).toBeInTheDocument();
    await user.selectOptions(ownerFilter, "Security");
    expect(ownerFilter).toHaveValue("Security");
  });

  it("TC-10.1.4 guides setup when the obligation work queue is empty", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractObligationsMock.mockResolvedValueOnce([]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));

    expect(await screen.findByText("Start with company profile or contract intake")).toBeInTheDocument();
    expect(screen.getByText(/add a contract, and attach mapped clauses/i)).toBeInTheDocument();
    expect(screen.getByText("Clause library search")).toBeInTheDocument();
  });

  it("TC-10.2.1 and TC-10.2.2 opens obligation detail with source content, tasks, and evidence", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationDetailMock.mockResolvedValueOnce(obligationDetail);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));

    expect(getContractObligationDetailMock).toHaveBeenCalledWith(
      obligationDashboardItem.contractClauseId,
      obligationDashboardItem.obligationId
    );
    expect(await screen.findByRole("region", { name: /obligation detail/i })).toBeInTheDocument();
    expect(screen.getByText("Contract involves FCI.")).toBeInTheDocument();
    expect(screen.getAllByText("Apply basic safeguarding controls.").length).toBeGreaterThan(0);
    expect(screen.getAllByRole("link", { name: "FAR 52.204-21" })[0]).toHaveAttribute(
      "href",
      "https://www.acquisition.gov/far/52.204-21"
    );
    expect(screen.getByText("Expert review required")).toBeInTheDocument();
    expect(screen.getByText(/Collect MFA configuration - Open due 2026-07-15/i)).toBeInTheDocument();
    expect(screen.getByText(/Access control policy - Approved/i)).toBeInTheDocument();
  });

  it("TC-10.2.3 updates obligation status and refreshes the dashboard row", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationDetailMock.mockResolvedValueOnce(obligationDetail);
    updateContractObligationStatusMock.mockResolvedValueOnce({
      data: {
        ...obligationDetail,
        status: "Blocked",
        statusCode: "blocked"
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));
    await user.selectOptions(await screen.findByLabelText("Update status"), "blocked");
    await user.click(screen.getByRole("button", { name: /save status/i }));

    expect(updateContractObligationStatusMock).toHaveBeenCalledWith(
      obligationDetail.contractClauseId,
      obligationDetail.obligationId,
      "blocked"
    );
    expect(await screen.findByText("Obligation status updated.")).toBeInTheDocument();
    expect(screen.getAllByText("Blocked").length).toBeGreaterThan(0);
  });

  it("TC-10.3.1 assigns an obligation to a tenant member", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getObligationAssignmentCandidatesMock.mockResolvedValueOnce([
      {
        userId: members[0].userId,
        displayName: members[0].displayName,
        roleName: members[0].roleName,
        assignmentEmailEnabled: true
      }
    ]);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationDetailMock.mockResolvedValueOnce(obligationDetail);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));
    await user.selectOptions(await screen.findByLabelText("Tenant member"), members[0].userId);
    expect(screen.getByLabelText("Also send assignment email")).toBeChecked();
    await user.click(screen.getByRole("button", { name: /assign owner/i }));

    expect(assignContractObligationOwnerMock).toHaveBeenCalledWith(
      obligationDetail.contractClauseId,
      obligationDetail.obligationId,
      {
        userId: members[0].userId,
        roleName: null,
        notify: true
      }
    );
    expect(await screen.findByText("Obligation owner assigned.")).toBeInTheDocument();
    expect(screen.getAllByText("Avery Admin").length).toBeGreaterThan(0);
  });

  it("UAT-09 loads active tenant members for Compliance Manager obligation assignment without ManageUsers", async () => {
    const assignmentCandidates = [
      {
        userId: "cccccccc-cccc-cccc-cccc-ccccccccccc4",
        displayName: "Devin Brooks",
        roleName: "Contributor",
        assignmentEmailEnabled: true
      }
    ];
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce({
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc6",
      userEmail: "priya.shah@example.com",
      roles: ["Compliance Manager"],
      permissions: ["ViewObligations", "ManageObligations"],
      rolePermissionMatrix: {}
    });
    getObligationAssignmentCandidatesMock.mockResolvedValueOnce(assignmentCandidates);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationDetailMock.mockResolvedValueOnce(obligationDetail);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));
    const memberSelect = await screen.findByLabelText("Tenant member");

    expect(getObligationAssignmentCandidatesMock).toHaveBeenCalled();
    expect(getTenantMembersMock).not.toHaveBeenCalled();
    expect(getTenantInvitationsMock).not.toHaveBeenCalled();
    expect(within(memberSelect).getByRole("option", { name: "Devin Brooks" })).toBeInTheDocument();
  });

  it("shows when the selected member has assignment email disabled", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getObligationAssignmentCandidatesMock.mockResolvedValueOnce([
      {
        userId: members[0].userId,
        displayName: members[0].displayName,
        roleName: "Auditor",
        assignmentEmailEnabled: false
      }
    ]);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationDetailMock.mockResolvedValueOnce(obligationDetail);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));
    await user.selectOptions(await screen.findByLabelText("Tenant member"), members[0].userId);

    expect(screen.getByLabelText("Also send assignment email")).toBeDisabled();
    expect(
      screen.getByText(
        new RegExp(`${members[0].displayName} has assignment emails disabled in their own notification preferences`, "i")
      )
    ).toBeInTheDocument();
    expect(screen.getByText(/Your Settings preferences do not control this member/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /assign owner/i }));
    expect(assignContractObligationOwnerMock).toHaveBeenCalledWith(
      obligationDetail.contractClauseId,
      obligationDetail.obligationId,
      {
        userId: members[0].userId,
        roleName: null,
        notify: false
      }
    );
  });

  it("TC-10.3.2 assigns an obligation to a role", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([obligationDashboardItem]);
    getContractObligationDetailMock.mockResolvedValueOnce(obligationDetail);
    assignContractObligationOwnerMock.mockResolvedValueOnce({
      data: {
        ...obligationDetail,
        ownerFunction: "Compliance Manager",
        assignedRoleName: "Compliance Manager"
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));
    await user.selectOptions(await screen.findByLabelText("Assign by"), "role");
    await user.selectOptions(screen.getByLabelText("Role"), "Compliance Manager");
    expect(screen.getByLabelText("Also send assignment email")).toBeDisabled();
    expect(screen.getByText(/Active members of this role receive an in-app notification/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /assign owner/i }));

    expect(assignContractObligationOwnerMock).toHaveBeenCalledWith(
      obligationDetail.contractClauseId,
      obligationDetail.obligationId,
      {
        userId: null,
        roleName: "Compliance Manager",
        notify: false
      }
    );
    expect(await screen.findByText("Obligation owner assigned.")).toBeInTheDocument();
    expect(screen.getAllByText("Compliance Manager").length).toBeGreaterThan(0);
  });

  it("hydrates the assignment controls and persistent summary from a saved role assignment", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([
      {
        ...obligationDashboardItem,
        ownerFunction: "ComplianceManager",
        assignedRoleName: "ComplianceManager"
      }
    ]);
    getContractObligationDetailMock.mockResolvedValueOnce({
      ...obligationDetail,
      ownerFunction: "ComplianceManager",
      assignedRoleName: "ComplianceManager"
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    await user.click(await screen.findByRole("button", { name: /view details/i }));

    expect(await screen.findByLabelText("Assign by")).toHaveValue("role");
    expect(screen.getByLabelText("Role")).toHaveValue("Compliance Manager");
    expect(screen.getByText(/Currently assigned to:/i).closest("p")).toHaveTextContent(
      "Currently assigned to: Compliance Manager (role queue)"
    );
  });

  it("shows signed-in member and role assignment queue counts and filters", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce({
      ...allWorkflowAccess,
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      roles: ["Compliance Manager"]
    });
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getContractObligationsMock.mockResolvedValueOnce([
      {
        ...obligationDashboardItem,
        id: "mine",
        title: "My direct obligation",
        assignedUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
        assignedUserDisplayName: "Signed-in member"
      },
      {
        ...obligationDashboardItem,
        id: "role",
        title: "Role obligation",
        ownerFunction: "ComplianceManager",
        assignedRoleName: "ComplianceManager"
      }
    ]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /obligations/i }));
    const myQueue = await screen.findByRole("button", { name: /My assignments 1/i });
    const roleQueue = screen.getByRole("button", { name: /Role assignments 1/i });
    await user.click(myQueue);
    expect(screen.getByText("My direct obligation")).toBeInTheDocument();
    expect(screen.queryByText("Role obligation")).not.toBeInTheDocument();
    await user.click(roleQueue);
    expect(screen.getByText("Role obligation")).toBeInTheDocument();
    expect(screen.queryByText("My direct obligation")).not.toBeInTheDocument();
  });

  it("TC-2.4.2 renders workspace actions and TC-3.2.3 hides restricted navigation", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(restrictedAccess);

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    const navigation = screen.getByRole("navigation", { name: /primary workspace navigation/i });

    expect(within(navigation).getByRole("link", { name: /dashboard/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /obligations/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /reports/i })).toBeInTheDocument();
    expect(within(navigation).queryByRole("link", { name: /profile/i })).not.toBeInTheDocument();
    expect(within(navigation).queryByRole("link", { name: /contracts/i })).not.toBeInTheDocument();
    expect(within(navigation).queryByRole("link", { name: /settings/i })).not.toBeInTheDocument();
    expect(getTenantMembersMock).not.toHaveBeenCalled();
    expect(getObligationAssignmentCandidatesMock).not.toHaveBeenCalled();
    expect(getTenantInvitationsMock).not.toHaveBeenCalled();
    expect(getNoCuiAcknowledgementStatusMock).not.toHaveBeenCalled();
    expect(exportCuiAuditLogsMock).not.toHaveBeenCalled();
  });

  it("UAT-02 lets auditors open report detail while generation and archive actions remain unavailable", async () => {
    const persistedReport = {
      id: "33333333-3333-3333-3333-333333333302",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      type: "ComplianceStatus",
      status: "Complete",
      title: "Auditor-visible compliance status report",
      generatedAt: "2026-07-28T21:00:00Z",
      generatedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      disclaimer: reportDisclaimer
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(restrictedAccess);
    getRecentReportsMock.mockResolvedValueOnce([persistedReport]);
    getReportArtifactMock.mockResolvedValueOnce({
      ...persistedReport,
      snapshot: {
        totalObligations: 7,
        highRiskObligations: 1,
        overdueTasks: 0,
        cmmcAssessments: 1,
        cmmcControlsImplemented: 4,
        cmmcControlsTotal: 5,
        subcontractorGaps: 0,
        highRiskItems: ["Auditor can inspect this persisted item."]
      }
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /reports/i }));

    expect(screen.getByRole("heading", { name: "Recent generated reports" })).toBeInTheDocument();
    expect(screen.getByText("Your role can view existing reports but cannot generate new reports or evidence packages.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Generate status" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Generate readiness" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Generate supplier report" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Generate package" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Auditor-visible compliance status report.*View report details/i }));
    const detail = await screen.findByLabelText("Generated report detail");
    expect(getReportArtifactMock).toHaveBeenCalledWith(persistedReport.id);
    expect(detail).toHaveFocus();
    expect(within(detail).getByText("Auditor can inspect this persisted item.")).toBeInTheDocument();
    expect(within(detail).queryByRole("button", { name: "Archive report" })).not.toBeInTheDocument();
    expect(within(detail).queryByRole("button", { name: "Download PDF" })).not.toBeInTheDocument();
    expect(within(detail).queryByRole("button", { name: "Print PDF" })).not.toBeInTheDocument();
    expect(within(detail).queryByRole("textbox", { name: "Archive reason" })).not.toBeInTheDocument();
    expect(generateComplianceStatusReportMock).not.toHaveBeenCalled();
    expect(generateCmmcReadinessReportMock).not.toHaveBeenCalled();
    expect(generateSubcontractorComplianceReportMock).not.toHaveBeenCalled();
    expect(generateEvidencePackageMock).not.toHaveBeenCalled();
  });

  it("shows PDF print and download actions only when the server grants ExportReports", async () => {
    const persistedReport = {
      id: "33333333-3333-3333-3333-333333333303",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      type: "ComplianceStatus",
      status: "Complete",
      title: "Owner export report",
      generatedAt: "2026-08-15T20:00:00Z",
      generatedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      disclaimer: reportDisclaimer
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce({
      ...allWorkflowAccess,
      roles: ["Owner"],
      permissions: [...allWorkflowAccess.permissions, "ExportReports"]
    });
    getRecentReportsMock.mockResolvedValueOnce([persistedReport]);
    getReportArtifactMock.mockResolvedValueOnce({
      ...persistedReport,
      snapshot: { totalObligations: 1, highRiskItems: [] }
    });
    const user = userEvent.setup();

    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.click(screen.getByRole("button", { name: /Owner export report.*View report details/i }));

    const detail = within(await screen.findByLabelText("Generated report detail"));
    expect(detail.getByRole("button", { name: "Download PDF" })).toBeInTheDocument();
    expect(detail.getByRole("button", { name: "Print PDF" })).toBeInTheDocument();
  });

  it("keeps contract navigation visible without loading evidence APIs for contract-only users", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce({
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc3",
      userEmail: "contracts@example.com",
      roles: ["Contracts"],
      permissions: ["ViewContracts", "ManageContracts"],
      rolePermissionMatrix: {}
    });
    getContractsMock.mockResolvedValueOnce([contract]);

    render(<App />);

    await screen.findByRole("heading", { name: "Dashboard" });
    const navigation = screen.getByRole("navigation", { name: /primary workspace navigation/i });

    expect(within(navigation).getByRole("link", { name: /dashboard/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /contracts/i })).toBeInTheDocument();
    expect(within(navigation).queryByRole("link", { name: /evidence/i })).not.toBeInTheDocument();
    expect(getNoCuiAcknowledgementStatusMock).toHaveBeenCalled();
    expect(getEvidenceItemsMock).not.toHaveBeenCalled();
    expect(getContentClassificationReviewItemsMock).not.toHaveBeenCalled();
  });

  it("TC-3.2.4 shows loading, empty, and error states", async () => {
    let resolveOverview: (value: typeof fallbackOverview) => void = () => undefined;
    getComplianceOverviewMock.mockReturnValueOnce(
      new Promise((resolve) => {
        resolveOverview = resolve;
      })
    );
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([]);

    const { unmount } = render(<App />);
    expect(screen.getByText("Loading workspace data")).toBeInTheDocument();
    resolveOverview(fallbackOverview);
    expect(await screen.findByText("API overview unavailable")).toBeInTheDocument();
    expect(screen.getByText("No dashboard alerts")).toBeInTheDocument();
    expect(screen.getByText("Source data unavailable")).toBeInTheDocument();

    unmount();
    cleanup();
    getComplianceOverviewMock.mockReset();
    getCurrentUserAccessMock.mockReset();
    getComplianceOverviewMock.mockRejectedValueOnce(new Error("API unavailable"));
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);

    render(<App />);
    expect(await screen.findByRole("alert")).toHaveClass("route-state--error");
    expect(screen.getByRole("alert")).toHaveTextContent("Workspace data could not be loaded");
  });

  it("keeps permission-based navigation visible when a downstream module load fails", async () => {
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getTenantMembersMock.mockRejectedValueOnce(new Error("Tenant members request was forbidden"));

    render(<App />);

    expect(await screen.findByRole("alert")).toHaveTextContent("Workspace data could not be loaded");
    const navigation = screen.getByRole("navigation", { name: /primary workspace navigation/i });

    expect(within(navigation).getByRole("link", { name: /dashboard/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /contracts/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /evidence/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /reports/i })).toBeInTheDocument();
    expect(within(navigation).getByRole("link", { name: /settings/i })).toBeInTheDocument();
  });

  it("does not present an API outage as dashboard-only authorization", async () => {
    getCurrentUserAccessMock.mockRejectedValueOnce(new Error("API unavailable"));

    render(<App />);

    expect(await screen.findByRole("alert")).toHaveTextContent("Workspace data could not be loaded");
    const navigation = screen.getByRole("navigation", { name: /primary workspace navigation/i });

    expect(within(navigation).queryAllByRole("link")).toHaveLength(0);
    expect(within(navigation).getByRole("status")).toHaveTextContent(
      "Navigation unavailable until the API connection is restored."
    );
    expect(screen.getByRole("button", { name: "Retry connection" })).toBeInTheDocument();
  });

  it("keeps user invitation actions in the role-aware settings route", async () => {
    const createdInvitation = {
      ...invitations[0],
      invitationId: "dddddddd-dddd-dddd-dddd-ddddddddddd5",
      email: "new.invite@example.com",
      invitationToken: "new-token",
      notificationPlaceholder: "Local invitation notification queued for new.invite@example.com with token new-token."
    };
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([]);
    createTenantInvitationMock.mockResolvedValueOnce({ data: createdInvitation, error: null });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /settings/i }));
    expect(screen.getByText(/Roles connect each person to the FeDril business goal/i)).toBeInTheDocument();
    expect(screen.getByText("MSP, CMMC consultant, govcon attorney, CPA, or compliance advisor")).toBeInTheDocument();
    expect(screen.getByText(/Reviews source-backed status, evidence, CMMC readiness/i)).toBeInTheDocument();

    await user.type(screen.getByLabelText("Email"), "new.invite@example.com");
    await user.selectOptions(screen.getByLabelText("Role"), "Auditor");
    await user.click(screen.getByRole("button", { name: /invite/i }));

    expect(createTenantInvitationMock).toHaveBeenCalledWith({
      email: "new.invite@example.com",
      roleName: "Auditor",
      expiresInDays: 7
    });
    expect(await screen.findByText("Invitation created.")).toBeInTheDocument();
    expect(screen.getByText("new.invite@example.com")).toBeInTheDocument();
  });

  it("shows the API reason when a tenant invitation is rejected", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([]);
    createTenantInvitationMock.mockResolvedValueOnce({
      data: null,
      error: "The email is already a member of the current tenant."
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /settings/i }));
    await user.type(screen.getByLabelText("Email"), "owner@example.com");
    await user.selectOptions(screen.getByLabelText("Role"), "Compliance Manager");
    await user.click(screen.getByRole("button", { name: /invite/i }));

    expect(await screen.findByText("The email is already a member of the current tenant.")).toBeInTheDocument();
    expect(screen.getByLabelText("Email")).toHaveValue("owner@example.com");
  });

  it("revokes a pending tenant invitation from Settings with an audit reason", async () => {
    const revokedInvitation = {
      ...invitations[0],
      status: "Revoked",
      revokedAt: "2026-06-16T12:00:00Z",
      revokedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      deliveryStatus: "Sent",
      notificationPlaceholder: "Invitation was revoked after email delivery.",
      updatedAt: "2026-06-16T12:00:00Z"
    };
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce([]);
    revokeTenantInvitationMock.mockResolvedValueOnce({ data: revokedInvitation, error: null });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /settings/i }));
    await user.click(screen.getByRole("button", { name: "Revoke invitation for pending@example.com" }));
    await user.type(screen.getByLabelText("Revocation reason"), "The user no longer requires tenant access.");
    await user.click(screen.getByRole("button", { name: "Confirm revoke" }));

    expect(revokeTenantInvitationMock).toHaveBeenCalledWith(invitations[0].invitationId, {
      reason: "The user no longer requires tenant access."
    });
    expect(await screen.findByText("Invitation for pending@example.com was revoked.")).toBeInTheDocument();
    expect(screen.getByText("Invitation was revoked after email delivery.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Revoke invitation for pending@example.com" })).not.toBeInTheDocument();
  });

  it("UAT-I02 deactivates a contributor from Settings with a required reason", async () => {
    const contributor = {
      ...members[0],
      membershipId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2",
      userId: "cccccccc-cccc-cccc-cccc-ccccccccccc2",
      email: "contributor@example.com",
      displayName: "Casey Contributor",
      roleName: "Contributor",
    };
    const deactivatedContributor = {
      ...contributor,
      membershipStatus: "Deactivated",
      updatedAt: "2026-09-17T21:00:00Z",
    };
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([
      { ...members[0] },
      contributor,
    ]);
    updateTenantMemberStatusMock.mockResolvedValueOnce({
      data: deactivatedContributor,
      error: null,
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /settings/i }));
    await user.click(
      screen.getByRole("button", {
        name: "Deactivate membership for Casey Contributor",
      }),
    );
    const dialog = screen.getByRole("dialog", {
      name: "Deactivate membership",
    });
    expect(within(dialog).getByText("Casey Contributor")).toBeInTheDocument();
    expect(within(dialog).getByText("Contributor")).toBeInTheDocument();
    expect(within(dialog).getByLabelText("Deactivation reason")).toBeRequired();

    fireEvent.submit(
      within(dialog)
        .getByRole("button", { name: "Deactivate membership" })
        .closest("form")!,
    );
    expect(await within(dialog).findByRole("alert")).toHaveTextContent(
      "Enter a reason",
    );

    await user.type(
      within(dialog).getByLabelText("Deactivation reason"),
      "The contributor no longer needs tenant access.",
    );
    await user.click(
      within(dialog).getByRole("button", { name: "Deactivate membership" }),
    );

    expect(updateTenantMemberStatusMock).toHaveBeenCalledWith(
      contributor.membershipId,
      "Deactivated",
      "The contributor no longer needs tenant access.",
    );
    expect(await screen.findByText(
      "Casey Contributor's membership was deactivated.",
    )).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getAllByText("Deactivated")).not.toHaveLength(0);
  });

  it("UAT-I02 does not offer deactivation for the Owner or last active Admin", async () => {
    const owner = {
      ...members[0],
      roleName: "Owner",
      displayName: "Workspace Owner",
    };
    const admin = {
      ...members[0],
      membershipId: "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2",
      displayName: "Only Admin",
      roleName: "Admin",
    };
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([owner, admin]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /settings/i }));
    expect(
      screen.getByText("Owner membership cannot be deactivated."),
    ).toBeInTheDocument();
    expect(
      screen.getByText("Last active Admin membership cannot be deactivated."),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /Deactivate membership for/ }),
    ).not.toBeInTheDocument();
  });

  it("TC-5.2.1, TC-5.2.3, and TC-5.2.4 renders tenant audit logs with filters and pagination", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([]);
    getCmmcAssessmentsMock.mockResolvedValueOnce([cmmcAssessment]);
    getCmmcPoamItemsMock.mockResolvedValueOnce([cmmcPoamItem]);
    getEvidenceItemsMock.mockResolvedValueOnce([evidenceMetadata]);
    getAuditLogEntityTypesMock.mockResolvedValueOnce(["Contract", "TenantInvitation"]);
    getAuditLogsMock.mockResolvedValueOnce({
      items: [
        {
          id: "51515151-5151-5151-5151-515151515101",
          tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
          actorUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          action: "Created",
          eventType: "notice-acknowledgement",
          classification: "Unclassified",
          mode: "NoCui",
          result: "succeeded",
          entityType: "TenantInvitation",
          entityId: "dddddddd-dddd-dddd-dddd-ddddddddddd1",
          occurredAt: "2026-06-15T12:00:00Z",
          ipAddress: "203.0.113.10",
          userAgent: "test",
          correlationId: "audit-table",
          summary: "Invitation was created.",
          metadata: {}
        },
        {
          id: "51515151-5151-5151-5151-515151515102",
          tenantId: evidenceMetadata.tenantId,
          actorUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          action: "Created",
          eventType: "EvidenceItem-Created",
          classification: "Fci",
          mode: "NoCui",
          result: "succeeded",
          entityType: "EvidenceItem",
          entityId: evidenceMetadata.id,
          occurredAt: "2026-06-15T12:01:00Z",
          ipAddress: "203.0.113.10",
          userAgent: "test",
          correlationId: "evidence-audit-table",
          summary: "Evidence metadata was created.",
          metadata: {}
        },
        {
          id: "51515151-5151-5151-5151-515151515103",
          tenantId: cmmcAssessment.tenantId,
          actorUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          action: "Created",
          eventType: "CmmcAssessment-Created",
          classification: null,
          mode: "NoCui",
          result: "succeeded",
          entityType: "CmmcAssessment",
          entityId: cmmcAssessment.id,
          occurredAt: "2026-06-15T12:02:00Z",
          ipAddress: "203.0.113.10",
          userAgent: "test",
          correlationId: "cmmc-audit-table",
          summary: "CMMC readiness assessment was created.",
          metadata: {}
        },
        {
          id: "51515151-5151-5151-5151-515151515104",
          tenantId: cmmcPoamItem.tenantId,
          actorUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
          action: "Created",
          eventType: "CmmcPoamItem-Created",
          classification: null,
          mode: "NoCui",
          result: "succeeded",
          entityType: "CmmcPoamItem",
          entityId: cmmcPoamItem.id,
          occurredAt: "2026-06-15T12:03:00Z",
          ipAddress: "203.0.113.10",
          userAgent: "test",
          correlationId: "cmmc-poam-audit-table",
          summary: "POA&M item was created.",
          metadata: {}
        }
      ],
      page: 1,
      pageSize: 5,
      totalCount: 6,
      hasNextPage: true,
      hasPreviousPage: false
    });
    getAuditLogsMock.mockResolvedValueOnce({
      items: [],
      page: 2,
      pageSize: 5,
      totalCount: 6,
      hasNextPage: false,
      hasPreviousPage: true
    });
    getAuditLogsMock.mockResolvedValueOnce({
      items: [],
      page: 1,
      pageSize: 5,
      totalCount: 0,
      hasNextPage: false,
      hasPreviousPage: false
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /settings/i }));
    expect(await screen.findByRole("table", { name: /tenant audit logs/i })).toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Audit log actions" })).toContainElement(screen.getByRole("button", { name: "Export matching events" }));
    expect(screen.getByText("Invitation was created.")).toBeInTheDocument();
    expect(screen.getAllByTestId("audit-row")[0]).toHaveTextContent("Invitation was created.");
    expect(screen.getByText("Current record: Access control policy")).toBeInTheDocument();
    expect(screen.getByText("Current record: Level 1 workspace")).toBeInTheDocument();
    expect(screen.getByText("Current record: MFA evidence gap")).toBeInTheDocument();
    expect(screen.getByText(/Page 1 of 2/)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /next/i }));
    expect(getAuditLogsMock).toHaveBeenLastCalledWith(expect.objectContaining({ page: 2, pageSize: 5 }));

    await user.type(screen.getByLabelText("Actor ID"), "cccccccc-cccc-cccc-cccc-ccccccccccc1");
    await user.selectOptions(screen.getByLabelText("Event type"), "blocked-upload");
    await user.selectOptions(screen.getByLabelText("Action"), "Created");
    await user.selectOptions(screen.getByLabelText("Classification"), "Cui");
    await user.selectOptions(screen.getByLabelText("Mode"), "NoCui");
    await user.selectOptions(screen.getByLabelText("Result"), "blocked");
    expect(screen.getByRole("option", { name: "Contract" })).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Entity"), "TenantInvitation");
    await user.click(screen.getByRole("button", { name: /filter/i }));

    expect(getAuditLogsMock).toHaveBeenLastCalledWith(
      expect.objectContaining({
        page: 1,
        pageSize: 5,
        actorUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
        action: "Created",
        eventType: "blocked-upload",
        classification: "Cui",
        mode: "NoCui",
        result: "blocked",
        entityType: "TenantInvitation"
      })
    );
    expect(await screen.findByText("No audit events match")).toBeInTheDocument();
  });

  it("Story 1A.8.2 exports every matching normalized CUI audit event for an authorized user", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(fallbackOverview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce([]);
    getTenantMembersMock.mockResolvedValueOnce([]);
    const createObjectUrl = vi.spyOn(URL, "createObjectURL").mockReturnValue("blob:audit-export");
    const revokeObjectUrl = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => undefined);
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => undefined);
    exportCuiAuditLogsMock.mockResolvedValueOnce({
      data: {
        tenantId: allWorkflowAccess.tenantId,
        generatedByUserId: allWorkflowAccess.userId,
        generatedAt: "2026-09-08T20:00:00Z",
        filters: { eventType: "blocked-upload", classification: "Cui", mode: "NoCui", result: "blocked" },
        events: [
          {
            id: "51515151-5151-5151-5151-515151515105",
            tenantId: allWorkflowAccess.tenantId,
            actorUserId: allWorkflowAccess.userId,
            action: "Rejected",
            eventType: "blocked-upload",
            classification: "Cui",
            mode: "NoCui",
            result: "blocked",
            entityType: "EvidenceUploadIntent",
            entityId: "upload-1",
            occurredAt: "2026-09-08T19:59:00Z",
            ipAddress: "203.0.113.10",
            userAgent: "test",
            correlationId: "audit-export",
            summary: "Upload was blocked by the active handling policy.",
            metadata: {}
          }
        ]
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);
    await user.click(await screen.findByRole("link", { name: /settings/i }));
    await user.selectOptions(screen.getByLabelText("Event type"), "blocked-upload");
    await user.selectOptions(screen.getByLabelText("Action"), "Rejected");
    await user.selectOptions(screen.getByLabelText("Classification"), "Cui");
    await user.selectOptions(screen.getByLabelText("Mode"), "NoCui");
    await user.selectOptions(screen.getByLabelText("Result"), "blocked");
    await user.click(screen.getByRole("button", { name: "Export matching events" }));

    expect(exportCuiAuditLogsMock).toHaveBeenCalledWith(expect.objectContaining({
      eventType: "blocked-upload",
      action: "Rejected",
      classification: "Cui",
      mode: "NoCui",
      result: "blocked"
    }));
    expect(await screen.findByText("1 matching audit events exported.")).toHaveAttribute("role", "status");
    expect(createObjectUrl).toHaveBeenCalledTimes(1);
    expect(click).toHaveBeenCalledTimes(1);
    expect(revokeObjectUrl).toHaveBeenCalledWith("blob:audit-export");
  });

  it("TC-4.1.1 and TC-4.1.2 shows the No-CUI notice before upload and disables upload controls", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /evidence/i }));

    expect(screen.getByText("No-CUI acknowledgement")).toBeInTheDocument();
    expect(screen.getByText(/compliance management only and is not ready to store CUI/i)).toBeInTheDocument();
    expect(screen.getByLabelText("Evidence file")).toBeDisabled();
    expect(screen.getByRole("button", { name: /upload evidence/i })).toBeDisabled();
    expect(screen.getByText(/upload is disabled until the No-CUI notice is acknowledged/i)).toBeInTheDocument();
  });

  it("TC-12.1 renders and creates reusable evidence metadata", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getEvidenceItemsMock.mockResolvedValueOnce([evidenceMetadata]);
    getContentClassificationReviewItemsMock.mockResolvedValueOnce([
      {
        tenantId: evidenceMetadata.tenantId,
        entityType: "EvidenceItem",
        entityId: evidenceMetadata.id,
        title: "Needs classification",
        classification: {
          classification: "Unknown",
          source: "UserSelected",
          confidence: null,
          reviewedByUserId: null,
          reviewedAt: null,
          reason: "Uploader was not sure.",
          isApprovedDemoContent: false
        },
        createdAt: "2026-06-15T12:00:00Z",
        reviewRoute: "review"
      }
    ]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /evidence/i }));
    expect(await screen.findByText("Evidence metadata")).toBeInTheDocument();
    expect(screen.getByText("Access control policy")).toBeInTheDocument();
    expect(screen.getByTestId("evidence-item")).toHaveTextContent("Access control policy");
    expect(screen.getByDisplayValue("obligation-fci-safeguards"),
    ).toBeInTheDocument();
    expect(
      screen.getByLabelText("Classification", { exact: true }),
    ).toBeDisabled();
    expect(
      screen.getByText(
        "Use Classification review and history above to review this item's classification.")).toBeInTheDocument();
    expect(screen.getByText("Classification review and history", { selector: "summary" })).toBeInTheDocument();
    expect(within(screen.getByLabelText("Evidence list")).getByText("Unclassified")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /new evidence/i }));
    await user.clear(screen.getByLabelText("Title"));
    await user.type(screen.getByLabelText("Title"), "Quarterly access review");
    await user.selectOptions(screen.getByLabelText("Type"), "AccessReview");
    await user.type(screen.getByLabelText("Tags"), "access-review, quarterly");
    await user.type(screen.getByLabelText("Obligations", { selector: "input" }), "obligation-access-review");
    expect(screen.getByRole("button", { name: /create metadata/i })).toBeDisabled();
    await user.selectOptions(screen.getByLabelText("Classification", { exact: true }), "Unclassified");
    await user.click(screen.getByRole("button", { name: /create metadata/i }));

    expect(createEvidenceMetadataMock).toHaveBeenCalledWith(
      expect.objectContaining({
        title: "Quarterly access review",
        type: "AccessReview",
        tags: ["access-review", "quarterly"],
        obligationIds: ["obligation-access-review"],
        classification: expect.objectContaining({ classification: "Unclassified" })
      })
    );
    expect(await screen.findByText("Evidence metadata created.")).toBeInTheDocument();
  });

  it("blocks evidence metadata submission when Expires is before Effective and accepts the boundary date", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getEvidenceItemsMock.mockResolvedValueOnce([]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /evidence/i }));
    const panel = within(await screen.findByLabelText("Evidence metadata"));
    await user.type(panel.getByLabelText("Title"), "Date validation evidence");
    await user.selectOptions(panel.getByLabelText("Classification", { exact: true }), "Unclassified");
    fireEvent.change(panel.getByLabelText("Effective"), { target: { value: "2026-08-01" } });
    fireEvent.change(panel.getByLabelText("Expires"), { target: { value: "2026-07-31" } });

    expect(panel.getByLabelText("Expires")).toHaveAttribute("min", "2026-08-01");
    expect(panel.getByRole("alert")).toHaveClass("field-error");
    expect(panel.getByRole("alert")).toHaveTextContent("Expires date must be on or after Effective date.");
    expect(panel.getByRole("button", { name: "Create metadata" })).toBeDisabled();
    expect(createEvidenceMetadataMock).not.toHaveBeenCalled();

    fireEvent.change(panel.getByLabelText("Expires"), { target: { value: "2026-08-01" } });
    expect(panel.queryByRole("alert")).not.toBeInTheDocument();
    await user.click(panel.getByRole("button", { name: "Create metadata" }));

    expect(createEvidenceMetadataMock).toHaveBeenCalledWith(
      expect.objectContaining({
        effectiveAt: "2026-08-01",
        expiresAt: "2026-08-01"
      })
    );
  });

  it("TC-1A.3.1.3 identifies synthetic demo evidence in the UI", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getEvidenceItemsMock.mockResolvedValueOnce([
      {
        ...evidenceMetadata,
        title: "Synthetic access control evidence",
        classification: {
          classification: "SyntheticCui",
          source: "ImportedDemoSeed",
          confidence: 1,
          reviewedByUserId: null,
          reviewedAt: "2026-06-18T12:00:00Z",
          reason: "Approved imported demo seed.",
          isApprovedDemoContent: true
        }
      }
    ]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /evidence/i }));

    expect(await screen.findByText("Synthetic access control evidence")).toBeInTheDocument();
    expect(within(screen.getByLabelText("Evidence list")).getByText("Synthetic demo data")).toBeInTheDocument();
  });

  it("TC-4.1.3 and TC-4.1.4 saves acknowledgement before enabling upload intent creation", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getEvidenceItemsMock.mockResolvedValueOnce([evidenceMetadata]);
    acknowledgeNoCuiNoticeMock.mockResolvedValueOnce({
      data: {
        isAcknowledged: true,
        noticeVersion: "no-cui-mvp-v1",
        noticeCopy:
          "The FeDril MVP is compliance management only and is not ready to store CUI. Do not upload CUI, classified information, ITAR/export-controlled technical data, SSNs, payroll, bank or tax details, protected medical or disability data, passwords, secrets, private keys, unrestricted security logs, or other prohibited sensitive content.",
        tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
        acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
        acknowledgedAt: "2026-06-14T12:00:00Z"
      },
      error: null
    });
    createEvidenceUploadIntentMock.mockResolvedValueOnce({
      data: {
        id: "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeee1",
        evidenceItemId: "00000000-0000-0000-0000-000000000041",
        tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
        createdByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
        fileName: "policy.pdf",
        contentType: "application/pdf",
        sizeBytes: 6,
        status: "upload-pending",
        validationStatus: "accepted",
        malwareScanStatus: "scan-pending",
        message: "No-CUI acknowledgement is on record.",
        noticeVersion: "no-cui-mvp-v1",
        attestationText:
          "I confirm this file does not contain CUI, classified information, export-controlled data, ITAR data, or sensitive government-furnished information.",
        expiresAt: "2026-06-14T12:15:00Z"
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /evidence/i }));
    const acknowledgeButton = screen.getByRole("button", { name: /i acknowledge the no-cui upload limitation/i });
    expect(acknowledgeButton).toBeDisabled();
    await user.click(screen.getByRole("checkbox", { name: "I will not upload, paste, import, or attach real CUI." }));
    await user.click(
      screen.getByRole("checkbox", {
        name: "I will not upload classified information, ITAR/export-controlled data, credentials, payroll records, SSNs, health data, or sensitive incident details."
      })
    );
    await user.click(screen.getByRole("checkbox", { name: "I will use synthetic, redacted, or non-sensitive data during the pilot." }));
    await user.click(
      screen.getByRole("checkbox", {
        name: "I understand FeDril reports are workflow guidance, not legal advice or certification decisions."
      })
    );
    expect(acknowledgeButton).toBeEnabled();
    await user.click(acknowledgeButton);

    expect(acknowledgeNoCuiNoticeMock).toHaveBeenCalledWith("no-cui-mvp-v1");
    expect(await screen.findByText("Acknowledgement saved.")).toBeInTheDocument();
    expect(screen.getAllByText("Acknowledged").length).toBeGreaterThan(0);
    const fileInput = screen.getByLabelText("Evidence file");
    expect(fileInput).toBeEnabled();

    await user.upload(fileInput, new File(["policy"], "policy.pdf", { type: "application/pdf" }));
    expect(screen.getByRole("button", { name: /upload evidence/i })).toBeDisabled();
    await user.selectOptions(screen.getByLabelText("Upload classification"), "Unclassified");
    await user.click(
      screen.getByLabelText(
        /I confirm this file does not contain CUI, classified information, export-controlled data, ITAR data, or sensitive government-furnished information/i
      )
    );
    await user.click(screen.getByRole("button", { name: /upload evidence/i }));

    expect(createEvidenceUploadIntentMock).toHaveBeenCalledWith(
      evidenceMetadata.id,
      expect.objectContaining({ name: "policy.pdf", type: "application/pdf" }),
      "Unclassified",
      "User selected Unclassified upload classification.",
      true
    );
    expect(await screen.findByText(/Uploaded policy.pdf/i)).toBeInTheDocument();
    expect(screen.getByText(/malware scan scan-pending/i)).toBeInTheDocument();
  });

  it("TC-4.2.1 and TC-4.2.2 shows server-side upload guardrail rejection messages", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getEvidenceItemsMock.mockResolvedValueOnce([evidenceMetadata]);
    getNoCuiAcknowledgementStatusMock.mockResolvedValueOnce({
      isAcknowledged: true,
      noticeVersion: "no-cui-mvp-v1",
      noticeCopy:
        "The FeDril MVP is compliance management only and is not ready to store CUI. Do not upload CUI, classified information, ITAR/export-controlled technical data, SSNs, payroll, bank or tax details, protected medical or disability data, passwords, secrets, private keys, unrestricted security logs, or other prohibited sensitive content.",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      acknowledgedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      acknowledgedAt: "2026-06-14T12:00:00Z"
    });
    createEvidenceUploadIntentMock.mockResolvedValueOnce({
      data: null,
      error: "File size exceeds the No-CUI MVP upload limit."
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /evidence/i }));
    expect(screen.getByText(/Allowed file types: PDF, PNG, JPG, TXT, CSV, DOCX, and XLSX/i)).toBeInTheDocument();

    const fileInput = screen.getByLabelText("Evidence file");
    await user.upload(fileInput, new File(["policy"], "policy.pdf", { type: "application/pdf" }));
    await user.selectOptions(screen.getByLabelText("Upload classification"), "Unclassified");
    await user.click(
      screen.getByLabelText(
        /I confirm this file does not contain CUI, classified information, export-controlled data, ITAR data, or sensitive government-furnished information/i
      )
    );
    await user.click(screen.getByRole("button", { name: /upload evidence/i }));

    expect(createEvidenceUploadIntentMock).toHaveBeenCalledWith(
      evidenceMetadata.id,
      expect.objectContaining({ name: "policy.pdf", type: "application/pdf" }),
      "Unclassified",
      "User selected Unclassified upload classification.",
      true
    );
    expect(await screen.findByText("File size exceeds the No-CUI MVP upload limit.")).toBeInTheDocument();
  });

  it("TC-13.1 and TC-13.3 renders CMMC readiness and creates assessment POA&M work", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getCmmcAssessmentsMock.mockResolvedValueOnce([cmmcAssessment]).mockResolvedValueOnce([cmmcAssessment]);
    getCmmcControlStatusesMock
      .mockResolvedValueOnce([cmmcControl])
      .mockResolvedValueOnce([cmmcControl])
      .mockResolvedValueOnce([cmmcControl]);
    getCmmcPoamItemsMock.mockResolvedValueOnce([cmmcPoamItem]).mockResolvedValueOnce([]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /cmmc/i }));
    expect(await screen.findByText("Level 1 workspace")).toBeInTheDocument();
    expect(screen.getByLabelText("Assessment name")).toHaveValue("Level 1 workspace");
    expect(screen.getByText("POA&M 1 open · 1 overdue")).toBeInTheDocument();
    const controlsRegion = screen.getByRole("region", { name: /cmmc control readiness/i });
    expect(within(controlsRegion).getByText("AC.L1-3.1.1 · Authorized access control")).toBeInTheDocument();
    expect(within(controlsRegion).getByText("Implemented · Met · CMMC Level 1 baseline reviewed 2026-06-15")).toBeInTheDocument();
    expect(within(controlsRegion).getByText("Evidence: Access control policy (Approved)")).toBeInTheDocument();
    expect(within(controlsRegion).getByText("Open POA&M: MFA evidence gap (Open, due 2026-07-15)")).toBeInTheDocument();
    expect(screen.getByText("AC.L1-3.1.1 · MFA evidence gap")).toBeInTheDocument();

    await user.clear(screen.getByLabelText("Assessment name"));
    await user.type(screen.getByLabelText("Assessment name"), "Level 1 workspace updated");
    await user.click(screen.getByRole("button", { name: /save assessment/i }));

    expect(updateCmmcAssessmentMock).toHaveBeenCalledWith(
      cmmcAssessment.id,
      expect.objectContaining({
        name: "Level 1 workspace updated",
        level: "Level1",
        framework: "FarBasicSafeguarding",
        ownerFunction: "Security"
      })
    );
    expect(await screen.findByText("CMMC readiness assessment updated.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /new assessment/i }));
    expect(screen.getByText("Create readiness assessment")).toBeInTheDocument();
    expect(screen.getByLabelText("Assessment name")).toHaveValue("");
    expect(screen.getByLabelText("Started")).toHaveValue("");
    expect(screen.getByLabelText("Affirmation due")).toHaveValue("");
    expect(screen.getAllByLabelText(/Owner/)[0]).toHaveValue("");
    expect(screen.queryByText("Selected")).not.toBeInTheDocument();
    expect(within(controlsRegion).queryByText("AC.L1-3.1.1 · Authorized access control")).not.toBeInTheDocument();
    expect(screen.queryByText("AC.L1-3.1.1 · MFA evidence gap")).not.toBeInTheDocument();
    expect(screen.getByText("No controls loaded yet")).toBeInTheDocument();
    expect(screen.getByText("No POA&M items yet")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /create assessment/i })).toBeInTheDocument();
    await user.clear(screen.getByLabelText("Assessment name"));
    await user.type(screen.getByLabelText("Assessment name"), "Level 2 workspace");
    await user.selectOptions(screen.getByLabelText("Target level"), "Level2");
    await user.type(screen.getByLabelText("Started"), "2026-06-15");
    await user.type(screen.getAllByLabelText(/Owner/)[0], "Security");
    await user.selectOptions(screen.getByLabelText("Contract link"), contract.id);
    await user.click(screen.getByRole("button", { name: /create assessment/i }));

    expect(createCmmcAssessmentMock).toHaveBeenCalledWith(
      expect.objectContaining({
        name: "Level 2 workspace",
        level: "Level2",
        framework: "NistSp800171Revision2",
        ownerFunction: "Security",
        contractIds: [contract.id]
      })
    );
    expect(await screen.findByText("CMMC readiness assessment created.")).toBeInTheDocument();

    const poamRegion = screen.getByRole("region", { name: /cmmc poa&m remediation/i });
    await user.selectOptions(within(poamRegion).getByLabelText("Control"), "AC.L1-3.1.1");
    await user.clear(within(poamRegion).getByLabelText("Gap"));
    await user.type(within(poamRegion).getByLabelText("Gap"), "MFA evidence gap");
    await user.clear(within(poamRegion).getByLabelText("Remediation plan"));
    await user.type(within(poamRegion).getByLabelText("Remediation plan"), "Collect configuration export and validate access review.");
    await user.type(within(poamRegion).getByLabelText("Due date"), "2026-07-15");
    await user.type(within(poamRegion).getByLabelText(/Owner/), "Security");
    await user.click(within(poamRegion).getByRole("button", { name: /create poa&m/i }));

    expect(createCmmcPoamItemMock).toHaveBeenCalledWith(
      "c232c232-c232-c232-c232-c232c232c232",
      expect.objectContaining({
        controlId: "AC.L1-3.1.1",
        weakness: "MFA evidence gap",
        plannedRemediation: "Collect configuration export and validate access review.",
        riskLevel: "High",
        status: "Open",
        ownerFunction: "Security",
        targetCompletionAt: "2026-07-15"
      })
    );
    expect(await screen.findByText("POA&M item created.")).toBeInTheDocument();
  });

  it("allows ViewCmmc tenant managers to administer SSP export policy without ExportReports", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce({
      ...allWorkflowAccess,
      roles: ["Owner"],
      permissions: ["ViewCmmc", "ManageTenant"]
    });
    getCmmcAssessmentsMock.mockResolvedValueOnce([]);
    getCmmcControlStatusesMock.mockResolvedValueOnce([]);
    getCmmcPoamItemsMock.mockResolvedValueOnce([]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /cmmc/i }));
    expect(await screen.findByLabelText("SSP external-share policy")).toBeInTheDocument();
    expect(screen.getByRole("checkbox", { name: /Require independent approval/ })).toBeChecked();
    expect(screen.getByText(/ExportReports permission is required/)).toBeInTheDocument();
    expect(screen.queryByRole("form", { name: "Generate SSP review package" })).not.toBeInTheDocument();
  });

  it("Story 30.2 calculates and renders a draft SPRS score without mixing reviewer notes into deductions", async () => {
    const level2Assessment = {
      ...cmmcAssessment,
      id: "c302c302-c302-c302-c302-c302c302c302",
      name: "Level 2 SPRS workspace",
      level: "Level2",
      framework: "NistSp800171Revision2"
    };
    const ruleSet = {
      id: "reviewed-rules",
      version: "2026.09-reviewed",
      state: "Published",
      sourceName: "Reviewed methodology",
      sourceUrl: "https://example.test/sprs",
      sourceSha256: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
      effectiveDate: "2026-01-01",
      lastReviewedAt: "2026-09-01",
      owner: "Content owner",
      reviewer: "Qualified reviewer",
      reviewDate: "2026-09-01",
      maximumScore: 110,
      rules: []
    };
    const calculation = {
      id: "30303030-3030-3030-3030-303030303030",
      tenantId: level2Assessment.tenantId,
      assessmentId: level2Assessment.id,
      ruleSetId: ruleSet.id,
      ruleSetVersion: ruleSet.version,
      ruleSetSourceUrl: ruleSet.sourceUrl,
      ruleSetSourceSha256: ruleSet.sourceSha256,
      maximumScore: 110,
      score: 105,
      totalDeduction: 5,
      lineItems: [{
        requirementId: "3.1.1",
        controlId: "AC.L2-3.1.1",
        title: "Authorized access",
        ruleDeduction: 5,
        appliedDeduction: 5,
        reason: "control-not-implemented",
        applicabilityRationale: null,
        controlStatus: "NotStarted",
        assessmentResult: "NotMet"
      }],
      unresolvedGaps: [{
        requirementId: "3.1.1",
        controlId: "AC.L2-3.1.1",
        title: "Authorized access",
        reason: "control-not-implemented"
      }],
      manualNotes: "Leadership review context.",
      manualNotesClassification: {
        classification: "Unclassified",
        source: "UserSelected",
        confidence: null,
        reviewedByUserId: null,
        reviewedAt: null,
        reason: "Reviewer selected the classification for draft SPRS calculation notes.",
        isApprovedDemoContent: false
      },
      generatedByUserId: allWorkflowAccess.userId,
      generatedAt: "2026-09-10T14:00:00Z"
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getCmmcAssessmentsMock.mockResolvedValueOnce([level2Assessment]);
    getCmmcControlStatusesMock.mockResolvedValueOnce([]);
    getCmmcPoamItemsMock.mockResolvedValueOnce([]);
    getSprsScoringRuleSetsMock.mockResolvedValueOnce([ruleSet]);
    getSprsScoreCalculationsMock.mockResolvedValueOnce([]);
    createSprsScoreCalculationMock.mockResolvedValueOnce({ data: calculation, error: null });
    const user = userEvent.setup();

    render(<App />);
    await user.click(await screen.findByRole("link", { name: /cmmc/i }));
    const workspace = screen.getByRole("region", { name: /draft sprs score calculation/i });
    await user.type(within(workspace).getByLabelText("Reviewer notes"), "Leadership review context.");
    await user.click(within(workspace).getByRole("button", { name: /calculate draft score/i }));

    expect(createSprsScoreCalculationMock).toHaveBeenCalledWith(level2Assessment.id, {
      ruleSetId: ruleSet.id,
      manualNotes: "Leadership review context.",
      manualNotesClassification: {
        classification: "Unclassified",
        source: "UserSelected",
        reason: "Reviewer selected the classification for draft SPRS calculation notes."
      },
      conditionalDeductionSelections: []
    });
    expect(await within(workspace).findByText("Draft score recalculated from the current Level 2 assessment status.")).toBeInTheDocument();
    expect(within(workspace).getByText("3.1.1 · Authorized access")).toBeInTheDocument();
    const currentResult = within(screen.getByLabelText("Current draft SPRS calculation"));
    expect(currentResult.getByText("Leadership review context.")).toBeInTheDocument();
    expect(currentResult.getByText(/Rule 2026.09-reviewed/)).toBeInTheDocument();
    expect(within(workspace).getByText("Calculation history (1)")).toBeInTheDocument();
  });

  it("Story 30.3 generates and renders a draft not-submitted SPRS readiness report", async () => {
    const level2Assessment = {
      ...cmmcAssessment,
      id: "c303c303-c303-c303-c303-c303c303c303",
      name: "Leadership SPRS review",
      level: "Level2"
    };
    const ruleSet = {
      id: "reviewed-rules",
      version: "2026.09-reviewed",
      state: "Published",
      sourceName: "Reviewed methodology",
      sourceUrl: "https://example.test/sprs",
      sourceSha256: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
      effectiveDate: "2026-01-01",
      lastReviewedAt: "2026-09-01",
      owner: "Content owner",
      reviewer: "Qualified reviewer",
      reviewDate: "2026-09-01",
      maximumScore: 110,
      rules: []
    };
    const report = {
      id: "30330330-3303-3033-0330-330330330303",
      tenantId: level2Assessment.tenantId,
      type: "SprsReadiness",
      status: "Complete",
      title: "SPRS readiness report - Leadership SPRS review",
      generatedAt: "2026-09-10T15:00:00Z",
      generatedByUserId: allWorkflowAccess.userId,
      disclaimer: "Draft readiness tracking only. FeDril has not submitted this score to SPRS.",
      snapshot: {
        assessmentId: level2Assessment.id,
        assessmentName: level2Assessment.name,
        score: 105,
        maximumScore: 110,
        totalDeduction: 5,
        ruleSetVersion: ruleSet.version,
        leadershipReviewStatus: "Pending",
        unresolvedControls: [{
          requirementId: "3.1.1",
          title: "Authorized access",
          evidenceStatus: "Missing",
          poamItemIds: ["aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"]
        }]
      }
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getCmmcAssessmentsMock.mockResolvedValueOnce([level2Assessment]);
    getSprsScoringRuleSetsMock.mockResolvedValueOnce([ruleSet]);
    generateSprsReadinessReportMock
      .mockResolvedValueOnce({ data: null, error: "The API could not be reached." })
      .mockResolvedValueOnce({ data: report, error: null });
    const user = userEvent.setup();

    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.selectOptions(screen.getByLabelText("Workflow classification"), "Unclassified");
    await user.selectOptions(screen.getByLabelText("Leadership review"), "Pending");
    await user.type(screen.getByLabelText("Reviewer notes"), "Leadership review context.");
    await user.click(screen.getByRole("button", { name: "Generate SPRS report" }));

    expect(await screen.findByText("The API could not be reached.")).toBeInTheDocument();
    const firstIdempotencyKey = generateSprsReadinessReportMock.mock.calls[0]?.[3];
    await user.click(screen.getByRole("button", { name: "Generate SPRS report" }));

    expect(generateSprsReadinessReportMock).toHaveBeenCalledWith(
      level2Assessment.id,
      {
        ruleSetId: ruleSet.id,
        reviewerNotes: "Leadership review context.",
        leadershipReviewStatus: "Pending",
        conditionalDeductionSelections: []
      },
      "Unclassified",
      expect.any(String)
    );
    await waitFor(() => expect(generateSprsReadinessReportMock).toHaveBeenCalledTimes(2));
    expect(generateSprsReadinessReportMock.mock.calls[1]?.[3]).toBe(firstIdempotencyKey);
    expect(await screen.findByText("Draft SPRS readiness report generated. No score was submitted to SPRS.")).toBeInTheDocument();
    const detail = screen.getByLabelText("Generated report detail");
    expect(within(detail).getByText(/has not submitted this score to SPRS/i)).toBeInTheDocument();
    expect(within(detail).getByText("3.1.1 · Authorized access · Evidence Missing · 1 POA&M reference")).toBeInTheDocument();
  });

  it("TC-14.1 renders subcontractor profiles and creates a linked subcontractor", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getSubcontractorsMock.mockResolvedValueOnce([subcontractor]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /subcontractors/i }));
    expect(await screen.findByText("Mission Supplier LLC")).toBeInTheDocument();
    expect(screen.getByText("CUI access yes · export-control yes · insurance 2027-01-31")).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Contract link"), contract.id);
    await user.click(screen.getByRole("button", { name: /create subcontractor/i }));

    expect(createSubcontractorMock).toHaveBeenCalledWith(
      expect.objectContaining({
        name: "Mission Supplier LLC",
        contactName: "Jane Contracts",
        roleDescription: "CUI helpdesk support",
        smallBusinessStatus: "Small",
        cmmcStatus: "Level 1 self-assessment draft",
        hasCuiAccess: true,
        hasExportControlledAccess: true,
        contractIds: [contract.id]
      })
    );
    expect(await screen.findByText("Subcontractor profile created.")).toBeInTheDocument();
  });

  it("TC-11.2.1, TC-11.2.2, and TC-11.2.3 renders calendar events, filters them, and marks overdue items", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getContractsMock.mockResolvedValueOnce([contract]);
    getCalendarEventsMock.mockResolvedValueOnce(calendarEvents);
    getCalendarEventsMock.mockResolvedValueOnce([calendarEvents[0]]);
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /calendar/i }));
    expect(await screen.findByRole("heading", { name: "Calendar agenda" })).toBeInTheDocument();
    expect(screen.getByText("Obligation follow-up")).toBeInTheDocument();
    expect(screen.getByText("Monthly status report")).toBeInTheDocument();
    expect(screen.getByText("Compliance status report")).toBeInTheDocument();
    expect(screen.getByLabelText("Overdue calendar item")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /3 total calendar agenda items/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /1 overdue calendar items/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /1 high-risk calendar items/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /2 calendar months represented/i })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /3 total calendar agenda items/i }));
    expect(screen.getByRole("heading", { name: "Calendar agenda" })).toBeInTheDocument();

    const ownerFilter =screen.getByLabelText("Owner");
    expect(ownerFilter.tagName).toBe("SELECT");
    await user.selectOptions(ownerFilter, "Contracts");
    await user.selectOptions(screen.getByLabelText("Status"), "open");
    await user.selectOptions(screen.getByLabelText("Risk"), "High");
    await user.selectOptions(screen.getByLabelText("Contract"), contract.id);
    await user.selectOptions(screen.getByLabelText("Module"), "Obligations");
    await user.click(screen.getByRole("button", { name: /apply filters/i }));

    expect(getCalendarEventsMock).toHaveBeenLastCalledWith(
      expect.objectContaining({
        owner: "Contracts",
        status: "open",
        risk: "High",
        contractId: contract.id,
        module: "Obligations"
      })
    );
    expect(await screen.findByText("1 calendar items matched.")).toBeInTheDocument();
    expect(ownerFilter).toHaveValue("Contracts");
    expect(
      within(ownerFilter).getByRole("option", { name: "Any owner" }),
    ).toBeInTheDocument();
    expect(
      within(ownerFilter).getByRole("option", { name: "Security" }),
    ).toBeInTheDocument();
    await user.selectOptions(ownerFilter, "Security");
    expect(ownerFilter).toHaveValue("Security");
  });

  it("explains report prerequisites without bypassing classification or governance gates", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    const user = userEvent.setup();

    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));

    expect(screen.getByText("Select a workflow classification above before generating any report.")).toBeInTheDocument();
    expect(screen.getByText(/No CMMC assessment is available/)).toBeInTheDocument();
    expect(screen.getByText("SPRS readiness needs a Level 2 CMMC assessment.")).toBeInTheDocument();
    expect(screen.getByText(/No published SPRS scoring rule is available/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Generate readiness" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Generate SPRS report" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Generate supplier report" })).toBeDisabled();

    await user.selectOptions(screen.getByLabelText("Workflow classification"), "Unclassified");
    expect(screen.queryByText("Select a workflow classification above before generating any report.")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Generate supplier report" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "Generate readiness" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Generate SPRS report" })).toBeDisabled();
    expect(generateSubcontractorComplianceReportMock).not.toHaveBeenCalled();
  });

  it("keeps SPRS generation disabled for a Level 1 assessment even with a published rule", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getCmmcAssessmentsMock.mockResolvedValueOnce([cmmcAssessment]);
    getSprsScoringRuleSetsMock.mockResolvedValueOnce([{
      id: "published-rule",
      version: "2026.09-reviewed",
      state: "Published",
      rules: []
    }]);
    const user = userEvent.setup();

    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.selectOptions(screen.getByLabelText("Workflow classification"), "Unclassified");

    expect(screen.getByRole("button", { name: "Generate readiness" })).toBeEnabled();
    expect(screen.getByText("SPRS readiness needs a Level 2 CMMC assessment.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Generate SPRS report" })).toBeDisabled();
    expect(generateSprsReadinessReportMock).not.toHaveBeenCalled();
  });

  it("UAT-13 displays the server disclaimer and opens generated report card details", async () => {
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    generateComplianceStatusReportMock.mockResolvedValueOnce({
      data: {
        id: "33333333-3333-3333-3333-333333333331",
        tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
        type: "ComplianceStatus",
        status: "Complete",
        title: "Compliance status report",
        generatedAt: "2026-07-27T20:00:00Z",
        generatedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
        disclaimer: reportDisclaimer,
        snapshot: {
          totalObligations: 12,
          highRiskObligations: 3,
          overdueTasks: 2,
          cmmcAssessments: 1,
          cmmcControlsImplemented: 2,
          cmmcControlsTotal: 5,
          subcontractorGaps: 1,
          highRiskItems: ["FAR 52.204-21 evidence review is overdue."]
        },
        exportHtml: "<strong>Unsafe stored HTML must not be rendered.</strong>"
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.click(screen.getByRole("button", { name: "Generate status" }));
    expect(generateComplianceStatusReportMock).not.toHaveBeenCalled();
    await user.selectOptions(screen.getByLabelText("Workflow classification"), "Unclassified");
    await user.click(screen.getByRole("button", { name: "Generate status" }));

    const detail = within(await screen.findByLabelText("Generated report detail"));
    expect(detail.getByRole("heading", { name: "Compliance status report" })).toBeInTheDocument();
    expect(detail.getByText(reportDisclaimer)).toBeInTheDocument();
    expect(detail.getByText("2 of 5 implemented")).toBeInTheDocument();
    expect(detail.getByText("FAR 52.204-21 evidence review is overdue.")).toBeInTheDocument();
    expect(screen.queryByText("Unsafe stored HTML must not be rendered.")).not.toBeInTheDocument();

    await user.click(detail.getByRole("button", { name: "Close detail" }));
    expect(screen.queryByLabelText("Generated report detail")).not.toBeInTheDocument();

    getReportArtifactMock.mockResolvedValueOnce({
      id: "33333333-3333-3333-3333-333333333331", tenantId: allWorkflowAccess.tenantId,
      type: "ComplianceStatus", status: "Complete", title: "Compliance status report",
      generatedAt: "2026-07-27T20:00:00Z", generatedByUserId: allWorkflowAccess.userId,
      disclaimer: reportDisclaimer, snapshot: { totalObligations: 12 }
    });
    await user.click(screen.getByRole("button", { name: /Compliance status report.*View report details/i }));
    expect(getReportArtifactMock).toHaveBeenCalledWith("33333333-3333-3333-3333-333333333331");
    expect(await screen.findByLabelText("Generated report detail")).toBeInTheDocument();
  });

  it("refreshes report history on focus, return and request without creating a snapshot", async () => {
    const first = {
      id: "first", tenantId: allWorkflowAccess.tenantId, type: "CmmcReadiness", status: "Complete",
      title: "Initial snapshot", generatedAt: "2026-07-27T20:00:00Z",
      generatedByUserId: allWorkflowAccess.userId, disclaimer: reportDisclaimer
    };
    const next = { ...first, id: "second", title: "Other session", generatedAt: "2026-07-27T21:00:00Z" };
    getCurrentUserAccessMock.mockResolvedValueOnce(restrictedAccess);
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getRecentReportsMock.mockResolvedValue([first]);
    const user = userEvent.setup();
    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));
    expect(await screen.findByText(first.title)).toBeVisible();
    getRecentReportsMock.mockResolvedValue([next, first]);
    fireEvent.focus(window);
    expect(await screen.findByText(next.title)).toBeVisible();
    expect(screen.getAllByTestId("report-card")).toHaveLength(2);
    getRecentReportsMock.mockRejectedValueOnce(new Error("temporary outage"));
    await user.click(screen.getByRole("button", { name: "Refresh history" }));
    expect(await screen.findByText(/could not refresh report history/i)).toBeVisible();
    expect(screen.getByText(first.title)).toBeVisible();
    await user.click(screen.getByRole("link", { name: /dashboard/i }));
    const reads = getRecentReportsMock.mock.calls.length;
    fireEvent.focus(window);
    expect(getRecentReportsMock).toHaveBeenCalledTimes(reads);
    getRecentReportsMock.mockResolvedValue([{ ...next, title: "New on return" }]);
    await user.click(screen.getByRole("link", { name: /reports/i }));
    expect(await screen.findByText("New on return")).toBeVisible();
    expect(screen.queryByText(first.title)).not.toBeInTheDocument();
    expect(generateCmmcReadinessReportMock).not.toHaveBeenCalled();
  });

  it("rejects foreign history and hides previously loaded detail on loss of access", async () => {
    const report = {
      id: "first", tenantId: restrictedAccess.tenantId, type: "CmmcReadiness", status: "Complete",
      title: "Authorized report", generatedAt: "2026-07-27T20:00:00Z",
      generatedByUserId: allWorkflowAccess.userId, disclaimer: reportDisclaimer
    };
    getCurrentUserAccessMock.mockResolvedValueOnce(restrictedAccess);
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getRecentReportsMock.mockResolvedValue([report]);
    getReportArtifactMock.mockResolvedValueOnce({ ...report, snapshot: { openGaps: [] } });
    const user = userEvent.setup();
    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.click(await screen.findByTestId("report-card"));
    expect(await screen.findByLabelText("Generated report detail")).toBeVisible();
    getRecentReportsMock.mockRejectedValueOnce(Object.assign(new Error("Forbidden"), { status: 403 }));
    fireEvent(document, new Event("visibilitychange"));
    expect(await screen.findByText(/history is unavailable/i)).toBeVisible();
    expect(screen.queryByLabelText("Generated report detail")).not.toBeInTheDocument();
    expect(screen.queryByText(report.title)).not.toBeInTheDocument();
    getRecentReportsMock.mockResolvedValueOnce([{ ...report, tenantId: "other", title: "Foreign report" }]);
    await user.click(screen.getByRole("button", { name: "Refresh history" }));
    expect(screen.queryByText("Foreign report")).not.toBeInTheDocument();
    expect(screen.getByText(/history is unavailable/i)).toBeVisible();
    await user.click(screen.getByRole("button", { name: "Refresh history" }));
    expect(await screen.findByText(report.title)).toBeVisible();
    expect(screen.queryByLabelText("Generated report detail")).not.toBeInTheDocument();
  });

  it("keeps one readiness snapshot on double click and ignores a late history response", async () => {
    const local = {
      id: "local", tenantId: allWorkflowAccess.tenantId, type: "CmmcReadiness", status: "Complete",
      title: "Local snapshot", generatedAt: "2026-07-27T20:00:00Z", snapshot: { openGaps: [] },
      generatedByUserId: allWorkflowAccess.userId, disclaimer: reportDisclaimer
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getCmmcAssessmentsMock.mockResolvedValueOnce([cmmcAssessment]);
    generateCmmcReadinessReportMock.mockResolvedValue({ data: local, error: null });
    const user = userEvent.setup();
    render(<App />);
    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.selectOptions(screen.getByLabelText("Workflow classification"), "Unclassified");
    let finish!: (rows: unknown[]) => void;
    getRecentReportsMock.mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
    fireEvent.focus(window);
    await user.dblClick(screen.getByRole("button", { name: "Generate readiness" }));
    expect(generateCmmcReadinessReportMock).toHaveBeenCalledTimes(1);
    await act(async () => finish([]));
    expect(screen.getByTestId("report-card")).toHaveTextContent(local.title);
    const remote = { ...local, id: "remote", title: "Remote snapshot", generatedAt: "2026-07-27T21:00:00Z" };
    getRecentReportsMock.mockResolvedValue([remote, local]);
    await user.click(screen.getByRole("button", { name: "Refresh history" }));
    const cards = screen.getAllByTestId("report-card");
    expect(cards).toHaveLength(2);
    expect(cards[0]).toHaveTextContent(remote.title);
    expect(cards[1]).toHaveTextContent(local.title);
    expect(screen.getByLabelText("Generated report detail")).toHaveTextContent(local.title);
    expect(generateCmmcReadinessReportMock).toHaveBeenCalledTimes(1);
  });

  it("UAT-13 reloads persisted report history and fetches detail when a recent report is clicked", async () => {
    const persistedReport = {
      id: "33333333-3333-3333-3333-333333333339",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      type: "ComplianceStatus",
      status: "Complete",
      title: "Compliance status report",
      generatedAt: "2026-07-27T21:00:00Z",
      generatedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      disclaimer: reportDisclaimer
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getRecentReportsMock.mockResolvedValueOnce([persistedReport]);
    getReportArtifactMock.mockResolvedValueOnce({
      ...persistedReport,
      snapshot: {
        totalObligations: 12,
        highRiskObligations: 3,
        overdueTasks: 2,
        cmmcAssessments: 1,
        cmmcControlsImplemented: 2,
        cmmcControlsTotal: 5,
        subcontractorGaps: 1,
        highRiskItems: ["Persisted high-risk report item."]
      }
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /reports/i }));
    expect(screen.getByRole("heading", { name: "Recent generated reports" })).toBeInTheDocument();
    expect(screen.getByTestId("report-card")).toHaveTextContent("Compliance status report");
    await user.click(screen.getByRole("button", { name: /Compliance status report.*Persisted report artifact/i }));

    expect(getRecentReportsMock).toHaveBeenCalledWith();
    expect(getReportArtifactMock).toHaveBeenCalledWith(persistedReport.id);
    const detail = within(await screen.findByLabelText("Generated report detail"));
    expect(detail.getByText("Persisted high-risk report item.")).toBeInTheDocument();
    expect(detail.getByText(reportDisclaimer)).toBeInTheDocument();
  });

  it("lets an admin archive and restore an immutable report with an explicit reason", async () => {
    const persistedReport = {
      id: "33333333-3333-3333-3333-333333333338",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      type: "ComplianceStatus",
      status: "Complete",
      title: "Immutable compliance status report",
      generatedAt: "2026-07-28T21:00:00Z",
      generatedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      disclaimer: reportDisclaimer,
      snapshot: {
        totalObligations: 12,
        highRiskObligations: 3,
        overdueTasks: 2,
        cmmcAssessments: 1,
        cmmcControlsImplemented: 2,
        cmmcControlsTotal: 5,
        subcontractorGaps: 1,
        highRiskItems: []
      }
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getRecentReportsMock.mockResolvedValueOnce([persistedReport]);
    getReportArtifactMock.mockResolvedValueOnce(persistedReport);
    archiveReportMock.mockResolvedValueOnce({
      data: {
        ...persistedReport,
        status: "Archived",
        archivedAt: "2026-07-28T22:00:00Z",
        archivedByUserId: allWorkflowAccess.userId,
        archiveReason: "Superseded by a corrected immutable snapshot."
      },
      error: null
    });
    restoreReportMock.mockResolvedValueOnce({
      data: {
        ...persistedReport,
        archivedAt: null,
        archivedByUserId: null,
        archiveReason: null
      },
      error: null
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.click(screen.getByRole("button", { name: /Immutable compliance status report.*View report details/i }));
    let detail = within(await screen.findByLabelText("Generated report detail"));
    await user.type(detail.getByRole("textbox", { name: "Archive reason" }), "Superseded by a corrected immutable snapshot.");
    await user.click(detail.getByRole("button", { name: "Archive report" }));

    expect(archiveReportMock).toHaveBeenCalledWith(
      persistedReport.id,
      "Superseded by a corrected immutable snapshot."
    );
    detail = within(await screen.findByLabelText("Generated report detail"));
    expect(detail.getByText("Superseded by a corrected immutable snapshot.")).toBeInTheDocument();
    await user.type(detail.getByRole("textbox", { name: "Restore reason" }), "Original report remains authoritative.");
    await user.click(detail.getByRole("button", { name: "Restore report" }));
    expect(restoreReportMock).toHaveBeenCalledWith(persistedReport.id, "Original report remains authoritative.");
    expect(within(await screen.findByLabelText("Generated report detail")).getByRole("button", { name: "Archive report" })).toBeInTheDocument();
  });

  it("UAT-13 loads tenant-scoped details when an approved evidence package card is clicked", async () => {
    const approvedPackage = {
      reportId: "33333333-3333-3333-3333-333333333332",
      tenantId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbb1",
      type: "PrimeEvidencePackage",
      title: "Prime review evidence package - No-CUI UAT",
      status: "Complete",
      generatedAt: "2026-07-27T20:05:00Z",
      generatedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
      disclaimer: reportDisclaimer,
      evidenceItems: [
        {
          evidenceItemId: evidenceMetadata.id,
          name: evidenceMetadata.title,
          type: evidenceMetadata.type,
          status: "Approved",
          approvedAt: "2026-07-27T19:55:00Z",
          approvedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1"
        }
      ]
    };
    getComplianceOverviewMock.mockResolvedValueOnce(overview);
    getCurrentUserAccessMock.mockResolvedValueOnce(allWorkflowAccess);
    getTenantInvitationsMock.mockResolvedValueOnce(invitations);
    getTenantMembersMock.mockResolvedValueOnce(members);
    getApprovedEvidencePackagesMock.mockResolvedValueOnce([approvedPackage]);
    getEvidencePackageMock.mockResolvedValueOnce({
      id: approvedPackage.reportId,
      tenantId: approvedPackage.tenantId,
      type: approvedPackage.type,
      status: approvedPackage.status,
      title: approvedPackage.title,
      generatedAt: approvedPackage.generatedAt,
      generatedByUserId: approvedPackage.generatedByUserId,
      disclaimer: reportDisclaimer,
      manifest: {
        title: approvedPackage.title,
        generatedAt: approvedPackage.generatedAt,
        scope: {
          obligationIds: [obligationDashboardItem.obligationId],
          contractIds: [contract.id],
          controlIds: ["AC.L1-3.1.1"],
          subcontractorIds: [],
          includesDraftOrRejectedEvidence: false
        },
        items: [
          {
            evidenceItemId: evidenceMetadata.id,
            title: evidenceMetadata.title,
            type: evidenceMetadata.type,
            status: "Approved",
            approvedAt: "2026-07-27T19:55:00Z",
            approvedByUserId: "cccccccc-cccc-cccc-cccc-ccccccccccc1",
            obligationIds: [obligationDashboardItem.obligationId],
            contractIds: [contract.id],
            controlIds: ["AC.L1-3.1.1"],
            subcontractorIds: [],
            manifestedAt: approvedPackage.generatedAt
          }
        ]
      },
      exportHtml: "<p>Stored artifact</p>"
    });
    const user = userEvent.setup();

    render(<App />);

    await user.click(await screen.findByRole("link", { name: /reports/i }));
    await user.click(screen.getByRole("button", { name: /Prime review evidence package.*View package details/i }));

    expect(getEvidencePackageMock).toHaveBeenCalledWith(approvedPackage.reportId);
    const detail = within(await screen.findByLabelText("Generated report detail"));
    expect(detail.getByText(reportDisclaimer)).toBeInTheDocument();
    expect(detail.getByText("Access control policy · Policy · Approved")).toBeInTheDocument();
    expect(detail.getByText("Evidence items").parentElement).toHaveTextContent("1");
  });
});
