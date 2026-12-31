using System.Text;
using System.Text.Json;
using System.Net;
using Gccs.Application.Common;
using Gccs.Application.Reports;
using Gccs.Application.Security;
using Gccs.Application.Tenancy;
using Gccs.Domain.Cmmc;
using Gccs.Domain.Common;
using Gccs.Domain.Compliance;
using Gccs.Domain.Evidence;
using Gccs.Domain.Reports;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Domain.Vendors;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Common;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Gccs.Infrastructure.Reports;

public sealed class EfReportRepository(
    GccsDbContext dbContext,
    ICurrentTenantContext tenantContext,
    TenantDataHandlingModePolicyService dataHandlingModePolicy) : IReportRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<ReportHistoryItemDto>> ListRecentReportsAsync(
        int limit,
        CancellationToken cancellationToken = default) =>
        await dbContext.Reports
            .AsNoTracking()
            .Where(report =>
                report.TenantId == tenantContext.TenantId &&
                (report.Type == ReportType.ComplianceStatus ||
                 report.Type == ReportType.CmmcReadiness ||
                 report.Type == ReportType.SprsReadiness ||
                 report.Type == ReportType.SubcontractorCompliance ||
                 report.Type == ReportType.LaborCompliance))
            .OrderByDescending(report => report.GeneratedAt)
            .ThenByDescending(report => report.Id)
            .Take(limit)
            .Select(report => new ReportHistoryItemDto(
                report.Id,
                report.TenantId,
                report.Type,
                report.Status,
                report.Title,
                report.GeneratedAt,
                report.GeneratedByUserId,
                report.ArchivedAt,
                report.ArchivedByUserId,
                report.ArchiveReason) { Classification = new ContentClassificationDto(
                    report.CurrentClassification != null ? report.CurrentClassification.Classification : report.Classification,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationSource : report.ClassificationSource,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationConfidence : report.ClassificationConfidence,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationReviewedByUserId : report.ClassificationReviewedByUserId,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationReviewedAt : report.ClassificationReviewedAt,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationReason : report.ClassificationReason,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationIsApprovedDemoContent : report.ClassificationIsApprovedDemoContent) })
            .ToArrayAsync(cancellationToken);

    private async Task<bool> CanReadSnapshotAsync(ReportType type, string json, CancellationToken ct)
    {
        if (type != ReportType.LaborCompliance || tenantContext.CanViewSensitiveEmployeeData) return true;
        // Older or malformed snapshots cannot be assumed to exclude employee details.
        try
        {
            using var snapshot = JsonDocument.Parse(json);
            if (snapshot.RootElement.ValueKind == JsonValueKind.Object &&
                snapshot.RootElement.TryGetProperty("includesSensitiveEmployeeData", out var included) &&
                included.ValueKind == JsonValueKind.False) return true;
        }
        catch (JsonException) { return false; }
        if (!tenantContext.IsBackgroundOperation) return false;

        // A PDF worker has no HTTP principal. Recheck the requesting member before rendering.
        var role = await dbContext.TenantMemberships.AsNoTracking()
            .Where(x => x.TenantId == tenantContext.TenantId && x.UserId == tenantContext.UserId &&
                x.Status == MembershipStatus.Active && x.User != null && x.User.Status == UserStatus.Active &&
                x.Tenant != null && (x.Tenant.Status == TenantStatus.Active || x.Tenant.Status == TenantStatus.Trialing))
            .Select(x => x.RoleName).SingleOrDefaultAsync(ct);
        if (!RoleCatalog.TryNormalizeRoleName(role, out var name)) return false;
        var permissions = RoleCatalog.GetPermissions(name);
        return permissions.Contains(Permission.ViewSensitiveEmployeeData) && permissions.Contains(Permission.ExportReports);
    }

    public async Task<ReportArtifactDetailDto?> GetReportArtifactAsync(
        Guid reportId,
        CancellationToken cancellationToken = default)
    {
        var report = await dbContext.Reports
            .AsNoTracking()
            .Where(candidate =>
                candidate.Id == reportId &&
                candidate.TenantId == tenantContext.TenantId &&
                (candidate.Type == ReportType.ComplianceStatus ||
                 candidate.Type == ReportType.CmmcReadiness ||
                 candidate.Type == ReportType.SprsReadiness ||
                 candidate.Type == ReportType.SubcontractorCompliance ||
                 candidate.Type == ReportType.LaborCompliance))
            .Select(candidate => new
            {
                candidate.Id,
                candidate.TenantId,
                candidate.Type,
                candidate.Status,
                candidate.Title,
                candidate.GeneratedAt,
                candidate.GeneratedByUserId,
                candidate.SnapshotJson,
                candidate.ArchivedAt,
                candidate.ArchivedByUserId,
                candidate.ArchiveReason,
                Classification = new ContentClassificationDto(
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.Classification : candidate.Classification,
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.ClassificationSource : candidate.ClassificationSource,
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.ClassificationConfidence : candidate.ClassificationConfidence,
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.ClassificationReviewedByUserId : candidate.ClassificationReviewedByUserId,
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.ClassificationReviewedAt : candidate.ClassificationReviewedAt,
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.ClassificationReason : candidate.ClassificationReason,
                    candidate.CurrentClassification != null ? candidate.CurrentClassification.ClassificationIsApprovedDemoContent : candidate.ClassificationIsApprovedDemoContent)
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (report is null || !await CanReadSnapshotAsync(report.Type, report.SnapshotJson, cancellationToken))
        {
            return null;
        }

        await EnsureReportUsableAsync(reportId, cancellationToken);
        JsonElement snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<JsonElement>(report.SnapshotJson, JsonOptions);
        }
        catch (JsonException)
        {
            snapshot = JsonSerializer.Deserialize<JsonElement>("{}", JsonOptions);
        }

        return new ReportArtifactDetailDto(
            report.Id,
            report.TenantId,
            report.Type,
            report.Status,
            report.Title,
            report.GeneratedAt,
            report.GeneratedByUserId,
            snapshot,
            report.ArchivedAt,
            report.ArchivedByUserId,
            report.ArchiveReason) { Classification = report.Classification };
    }

    public async Task<ReportLifecycleTransitionDto?> SetArchiveStateAsync(
        Guid reportId,
        bool archived,
        Guid actorUserId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var report = await dbContext.Reports.Include(r => r.CurrentClassification).SingleOrDefaultAsync(
            candidate =>
                candidate.Id == reportId &&
                candidate.TenantId == tenantContext.TenantId &&
                (candidate.Type == ReportType.ComplianceStatus ||
                 candidate.Type == ReportType.CmmcReadiness ||
                 candidate.Type == ReportType.SprsReadiness ||
                 candidate.Type == ReportType.SubcontractorCompliance ||
                 candidate.Type == ReportType.LaborCompliance),
            cancellationToken);
        if (report is null || !await CanReadSnapshotAsync(report.Type, report.SnapshotJson, cancellationToken))
        {
            return null;
        }

        // This endpoint returns the snapshot; lifecycle mutations must not become a restricted-content read bypass.
        await EnsureReportUsableAsync(reportId, cancellationToken);
        var previousStatus = report.Status;
        var alreadyInRequestedState = archived
            ? report.Status == ReportStatus.Archived
            : report.Status != ReportStatus.Archived;
        if (!alreadyInRequestedState)
        {
            var now = DateTimeOffset.UtcNow;
            if (archived)
            {
                report.StatusBeforeArchive = report.Status;
                report.Status = ReportStatus.Archived;
                report.ArchivedAt = now;
                report.ArchivedByUserId = actorUserId;
                report.ArchiveReason = reason;
            }
            else
            {
                report.Status = report.StatusBeforeArchive ?? ReportStatus.Complete;
                report.StatusBeforeArchive = null;
                report.ArchivedAt = null;
                report.ArchivedByUserId = null;
                report.ArchiveReason = null;
            }

            report.UpdatedAt = now;
            report.UpdatedByUserId = actorUserId;
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                dbContext.Entry(report).State = EntityState.Detached;
                report = await dbContext.Reports
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        candidate =>
                            candidate.Id == reportId &&
                            candidate.TenantId == tenantContext.TenantId,
                        cancellationToken);
                if (report is null)
                {
                    return null;
                }

                alreadyInRequestedState = true;
            }
        }

        JsonElement snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<JsonElement>(report.SnapshotJson, JsonOptions);
        }
        catch (JsonException)
        {
            snapshot = JsonSerializer.Deserialize<JsonElement>("{}", JsonOptions);
        }

        return new ReportLifecycleTransitionDto(
            new ReportArtifactDetailDto(
                report.Id,
                report.TenantId,
                report.Type,
                report.Status,
                report.Title,
                report.GeneratedAt,
                report.GeneratedByUserId,
                snapshot,
                report.ArchivedAt,
                report.ArchivedByUserId,
                report.ArchiveReason) { Classification = ClassificationMetadata.Read(report.CurrentClassification ?? (IClassifiedContentEntity)report) },
            previousStatus,
            !alreadyInRequestedState);
    }

    public async Task<IReadOnlyList<ApprovedEvidencePackageDto>> ListApprovedEvidencePackagesAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var reports = await dbContext.Reports
            .AsNoTracking()
            .Where(report =>
                report.TenantId == tenantId &&
                report.Type == ReportType.PrimeEvidencePackage &&
                report.Status == ReportStatus.Complete)
            .OrderByDescending(report => report.GeneratedAt)
            .Select(report => new
            {
                report.Id,
                report.TenantId,
                report.Type,
                report.Title,
                report.Status,
                report.GeneratedAt,
                report.GeneratedByUserId,
                Classification = new ContentClassificationDto(
                    report.CurrentClassification != null ? report.CurrentClassification.Classification : report.Classification,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationSource : report.ClassificationSource,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationConfidence : report.ClassificationConfidence,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationReviewedByUserId : report.ClassificationReviewedByUserId,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationReviewedAt : report.ClassificationReviewedAt,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationReason : report.ClassificationReason,
                    report.CurrentClassification != null ? report.CurrentClassification.ClassificationIsApprovedDemoContent : report.ClassificationIsApprovedDemoContent)
            })
            .ToListAsync(cancellationToken);

        var reportIds = reports.Select(report => report.Id).ToArray();
        var evidenceByReportId = await dbContext.Set<ReportEvidenceEntity>()
            .AsNoTracking()
            .Where(link => reportIds.Contains(link.ReportId))
            .Join(
                dbContext.EvidenceItems.AsNoTracking().Where(evidence =>
                    evidence.TenantId == tenantId &&
                    evidence.Status == EvidenceStatus.Approved),
                link => link.EvidenceItemId,
                evidence => evidence.Id,
                (link, evidence) => new
                {
                    link.ReportId,
                    Item = new ApprovedEvidencePackageItemDto(
                        evidence.Id,
                        evidence.Name,
                        evidence.Type,
                        evidence.Status,
                        evidence.ApprovedAt,
                        evidence.ApprovedByUserId)
                })
            .ToListAsync(cancellationToken);

        var evidenceLookup = evidenceByReportId
            .GroupBy(item => item.ReportId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ApprovedEvidencePackageItemDto>)group.Select(item => item.Item).ToArray());

        return reports
            .Select(report => new ApprovedEvidencePackageDto(
                report.Id,
                report.TenantId,
                report.Type,
                report.Title,
                report.Status,
                report.GeneratedAt,
                report.GeneratedByUserId,
                evidenceLookup.GetValueOrDefault(report.Id, [])) { Classification = report.Classification })
            .ToArray();
    }

    public async Task<EvidencePackageReportDto> GenerateEvidencePackageAsync(
        EvidencePackageGenerateRequest request,
        Guid actorUserId,
        bool includeDraftOrRejectedEvidence,
        CancellationToken cancellationToken = default, Gccs.Application.Common.ContentClassificationRequest? classification = null,
        ReportRequestIdentity? identity = null)
    {
        var contractIds = NormalizeGuids(request.ContractIds);
        var subcontractorIds = NormalizeGuids(request.SubcontractorIds);
        await VerifyScopeAsync(contractIds, subcontractorIds, cancellationToken);
        var existing = await FindReplayAsync(ReportType.PrimeEvidencePackage, actorUserId, identity, cancellationToken, classification);
        if (existing is not null)
        {
            var stored = JsonSerializer.Deserialize<EvidencePackageManifestDto>(existing.SnapshotJson, JsonOptions)
                ?? throw new InvalidOperationException("The stored report snapshot is invalid.");
            return ToDto(existing, stored) with { IsReplay = true };
        }

        var generatedAt = DateTimeOffset.UtcNow;
        var obligationIds = NormalizeStrings(request.ObligationIds);
        var controlIds = NormalizeStrings(request.ControlIds);
        var allowedStatuses = includeDraftOrRejectedEvidence
            ? new[] { EvidenceStatus.Approved, EvidenceStatus.Draft, EvidenceStatus.Rejected }
            : [EvidenceStatus.Approved];

        var evidenceItems = await dbContext.EvidenceItems
            .AsNoTracking()
            .Include(evidence => evidence.Obligations)
            .Include(evidence => evidence.Contracts)
            .Include(evidence => evidence.Controls)
            .Where(evidence =>
                evidence.TenantId == tenantContext.TenantId &&
                allowedStatuses.Contains(evidence.Status) &&
                (
                    (obligationIds.Count > 0 && evidence.Obligations.Any(link => obligationIds.Contains(link.ObligationId))) ||
                    (contractIds.Count > 0 && evidence.Contracts.Any(link => contractIds.Contains(link.ContractId))) ||
                    (controlIds.Count > 0 && evidence.Controls.Any(link => controlIds.Contains(link.ControlId))) ||
                    (subcontractorIds.Count > 0 && dbContext.Set<SubcontractorEvidenceEntity>().Any(link =>
                        link.EvidenceItemId == evidence.Id &&
                        subcontractorIds.Contains(link.SubcontractorId)))))
            .OrderBy(evidence => evidence.Name)
            .ThenBy(evidence => evidence.Id)
            .ToArrayAsync(cancellationToken);

        var evidenceIds = evidenceItems.Select(evidence => evidence.Id).ToArray();
        foreach (var evidence in evidenceItems)
        {
            await EnsureEvidenceAllowedForReportAsync(evidence, actorUserId, cancellationToken);
            ContentClassificationPolicy.EnsureProcessable(evidence.Classification, "Evidence package generation");
        }
        EnsureOutputClassification(classification, evidenceItems);

        var subcontractorLinks = await dbContext.Set<SubcontractorEvidenceEntity>()
            .AsNoTracking()
            .Where(link => evidenceIds.Contains(link.EvidenceItemId))
            .ToListAsync(cancellationToken);
        var subcontractorsByEvidenceId = subcontractorLinks
            .GroupBy(link => link.EvidenceItemId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<Guid>)group.Select(link => link.SubcontractorId).Distinct().Order().ToArray());
        var title = string.IsNullOrWhiteSpace(request.Title)
            ? "Evidence package"
            : request.Title.Trim();
        var scope = new EvidencePackageScopeDto(
            obligationIds,
            contractIds,
            controlIds,
            subcontractorIds,
            includeDraftOrRejectedEvidence);
        var manifestItems = evidenceItems
            .Select(evidence => new EvidencePackageManifestItemDto(
                evidence.Id,
                evidence.Name,
                evidence.Type,
                evidence.Status,
                evidence.ApprovedAt,
                evidence.ApprovedByUserId,
                evidence.Obligations.Select(link => link.ObligationId).Distinct().Order(StringComparer.Ordinal).ToArray(),
                evidence.Contracts.Select(link => link.ContractId).Distinct().Order().ToArray(),
                evidence.Controls.Select(link => link.ControlId).Distinct().Order(StringComparer.Ordinal).ToArray(),
                subcontractorsByEvidenceId.GetValueOrDefault(evidence.Id, []),
                generatedAt))
            .ToArray();
        var manifest = new EvidencePackageManifestDto(title, generatedAt, scope, manifestItems);
        var entity = new ReportEntity
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            Type = ReportType.PrimeEvidencePackage,
            IdempotencyKey = identity?.Key,
            RequestFingerprint = identity?.Fingerprint,
            Title = title,
            Status = ReportStatus.Complete,
            GeneratedAt = generatedAt,
            GeneratedByUserId = actorUserId,
            SnapshotJson = JsonSerializer.Serialize(manifest, JsonOptions),
            ExportHtml = BuildHtml(manifest),
            CreatedAt = generatedAt,
            CreatedByUserId = actorUserId
        };
        entity.Contracts = contractIds
            .Select(contractId => new ReportContractEntity
            {
                ReportId = entity.Id,
                ContractId = contractId
            })
            .ToArray();
        entity.Obligations = obligationIds
            .Select(obligationId => new ReportObligationEntity
            {
                ReportId = entity.Id,
                ObligationId = obligationId
            })
            .ToArray();
        entity.EvidenceItems = evidenceIds
            .Select(evidenceItemId => new ReportEvidenceEntity
            {
                ReportId = entity.Id,
                EvidenceItemId = evidenceItemId
            })
            .ToArray();

        ApplyInitialClassification(entity, classification);
        dbContext.Reports.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity, manifest);
    }

    public async Task<EvidencePackageReportDto?> GetEvidencePackageAsync(
        Guid reportId,
        CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.Reports
            .AsNoTracking()
            .Include(report => report.CurrentClassification)
            .SingleOrDefaultAsync(
                report =>
                    report.Id == reportId &&
                    report.TenantId == tenantContext.TenantId &&
                    report.Type == ReportType.PrimeEvidencePackage,
                cancellationToken);
        if (entity is null)
        {
            return null;
        }

        await EnsureReportUsableAsync(reportId, cancellationToken);
        var manifest = JsonSerializer.Deserialize<EvidencePackageManifestDto>(entity.SnapshotJson, JsonOptions) ??
            new EvidencePackageManifestDto(
                entity.Title,
                entity.GeneratedAt,
                new EvidencePackageScopeDto([], [], [], [], false),
                []);
        return ToDto(entity, manifest);
    }

    public async Task<SubcontractorComplianceReportDto> GenerateSubcontractorComplianceReportAsync(
        Guid? contractId,
        Guid actorUserId,
        CancellationToken cancellationToken = default, Gccs.Application.Common.ContentClassificationRequest? classification = null,
        ReportRequestIdentity? identity = null)
    {
        if (contractId.HasValue)
            await VerifyScopeAsync([contractId.Value], [], cancellationToken);
        var existing = await FindReplayAsync(ReportType.SubcontractorCompliance, actorUserId, identity, cancellationToken);
        if (existing is not null)
        {
            var stored = JsonSerializer.Deserialize<SubcontractorComplianceSnapshotDto>(existing.SnapshotJson, JsonOptions)
                ?? throw new InvalidOperationException("The stored report snapshot is invalid.");
            return ToDto(existing, stored) with { IsReplay = true };
        }

        var generatedAt = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(generatedAt.UtcDateTime);
        Guid[]? scopedSubcontractorIds = null;
        if (contractId.HasValue)
        {
            scopedSubcontractorIds = await dbContext.Set<ContractSubcontractorEntity>()
                .AsNoTracking()
                .Join(
                    dbContext.Contracts.AsNoTracking().Where(contract => contract.TenantId == tenantContext.TenantId),
                    link => link.ContractId,
                    contract => contract.Id,
                    (link, contract) => new { link.ContractId, link.SubcontractorId })
                .Where(link => link.ContractId == contractId.Value)
                .Select(link => link.SubcontractorId)
                .Distinct()
                .ToArrayAsync(cancellationToken);
        }

        var subcontractors = await dbContext.Subcontractors
            .AsNoTracking()
            .Where(subcontractor =>
                subcontractor.TenantId == tenantContext.TenantId &&
                (scopedSubcontractorIds == null || scopedSubcontractorIds.Contains(subcontractor.Id)))
            .OrderBy(subcontractor => subcontractor.Name)
            .ToArrayAsync(cancellationToken);
        var subcontractorIds = subcontractors.Select(subcontractor => subcontractor.Id).ToArray();
        var flowDowns = await dbContext.FlowDownClauses
            .AsNoTracking()
            .Where(flowDown =>
                subcontractorIds.Contains(flowDown.SubcontractorId) &&
                (!contractId.HasValue || flowDown.ContractId == contractId.Value))
            .OrderBy(flowDown => flowDown.ClauseNumber)
            .ToArrayAsync(cancellationToken);
        var flowDownIds = flowDowns.Select(flowDown => flowDown.Id).ToArray();
        var evidenceRequests = await dbContext.SubcontractorEvidenceRequests
            .AsNoTracking()
            .Where(request =>
                request.TenantId == tenantContext.TenantId &&
                subcontractorIds.Contains(request.SubcontractorId) &&
                (!contractId.HasValue ||
                    (request.RelatedFlowDownClauseId.HasValue && flowDownIds.Contains(request.RelatedFlowDownClauseId.Value))))
            .OrderBy(request => request.DueDate)
            .ToArrayAsync(cancellationToken);
        var flowDownsBySubcontractor = flowDowns
            .GroupBy(flowDown => flowDown.SubcontractorId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var requestsBySubcontractor = evidenceRequests
            .GroupBy(request => request.SubcontractorId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var rows = subcontractors
            .Select(subcontractor =>
            {
                var subcontractorFlowDowns = flowDownsBySubcontractor.GetValueOrDefault(subcontractor.Id, []);
                var subcontractorRequests = requestsBySubcontractor.GetValueOrDefault(subcontractor.Id, []);
                var requestDtos = subcontractorRequests
                    .Select(request =>
                    {
                        var isTerminal = request.Status is SubcontractorEvidenceRequestStatus.Satisfied or SubcontractorEvidenceRequestStatus.Cancelled;
                        var isMissing = request.ReceivedEvidenceItemId is null && !isTerminal;
                        var isOverdue = !isTerminal && (request.Status == SubcontractorEvidenceRequestStatus.Overdue || request.DueDate < today);
                        return new SubcontractorReportEvidenceRequestDto(
                            request.Id,
                            request.RequestedItem,
                            request.DueDate,
                            request.Status,
                            request.RelatedFlowDownClauseId,
                            isMissing,
                            isOverdue);
                    })
                    .ToArray();
                return new SubcontractorComplianceRowDto(
                    subcontractor.Id,
                    subcontractor.Name,
                    subcontractor.Status,
                    subcontractor.CmmcStatus,
                    subcontractor.InsuranceExpiresAt,
                    subcontractor.NdaStatus,
                    subcontractorFlowDowns
                        .Select(flowDown => new SubcontractorReportFlowDownDto(
                            flowDown.Id,
                            flowDown.ContractId,
                            flowDown.ClauseNumber,
                            flowDown.Title,
                            flowDown.Status))
                        .ToArray(),
                    requestDtos,
                    requestDtos.Any(request => request.IsMissing),
                    requestDtos.Any(request => request.IsOverdue));
            })
            .ToArray();
        var openFlowDowns = rows.Sum(row => row.FlowDowns.Count(flowDown =>
            flowDown.Status is not FlowDownStatus.Signed and not FlowDownStatus.Waived and not FlowDownStatus.NotApplicable));
        var snapshot = new SubcontractorComplianceSnapshotDto(
            contractId,
            generatedAt,
            rows.Length,
            rows.Sum(row => row.EvidenceRequests.Count(request => request.IsMissing)),
            rows.Sum(row => row.EvidenceRequests.Count(request => request.IsOverdue)),
            openFlowDowns,
            rows);
        var exportCsv = BuildCsv(snapshot);
        var entity = new ReportEntity
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            Type = ReportType.SubcontractorCompliance,
            IdempotencyKey = identity?.Key,
            RequestFingerprint = identity?.Fingerprint,
            Title = contractId.HasValue ? "Subcontractor compliance report - contract" : "Subcontractor compliance report",
            Status = ReportStatus.Complete,
            GeneratedAt = generatedAt,
            GeneratedByUserId = actorUserId,
            SnapshotJson = JsonSerializer.Serialize(snapshot, JsonOptions),
            ExportHtml = exportCsv,
            CreatedAt = generatedAt,
            CreatedByUserId = actorUserId
        };
        if (contractId.HasValue)
        {
            entity.Contracts = [new ReportContractEntity { ReportId = entity.Id, ContractId = contractId.Value }];
        }

        ApplyInitialClassification(entity, classification);
        dbContext.Reports.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity, snapshot);
    }

    public async Task<ComplianceStatusReportDto> GenerateComplianceStatusReportAsync(
        Guid actorUserId,
        CancellationToken cancellationToken = default, Gccs.Application.Common.ContentClassificationRequest? classification = null,
        ReportRequestIdentity? identity = null)
    {
        var existing = await FindReplayAsync(ReportType.ComplianceStatus, actorUserId, identity, cancellationToken);
        if (existing is not null)
        {
            var stored = JsonSerializer.Deserialize<ComplianceStatusReportSnapshotDto>(existing.SnapshotJson, JsonOptions)
                ?? throw new InvalidOperationException("The stored report snapshot is invalid.");
            return ToDto(existing, stored) with { IsReplay = true };
        }

        var generatedAt = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(generatedAt.UtcDateTime);

        var tenantObligationIds = await dbContext.Set<ContractClauseObligationEntity>()
            .AsNoTracking()
            .Join(
                dbContext.Set<ContractClauseEntity>().AsNoTracking(),
                link => link.ContractClauseId,
                clause => clause.Id,
                (link, clause) => new { link.ObligationId, clause.ContractId })
            .Join(
                dbContext.Contracts.AsNoTracking().Where(contract => contract.TenantId == tenantContext.TenantId),
                item => item.ContractId,
                contract => contract.Id,
                (item, _) => item.ObligationId)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var obligations = await dbContext.Obligations
            .AsNoTracking()
            .Where(obligation => tenantObligationIds.Contains(obligation.Id))
            .ToArrayAsync(cancellationToken);

        var tasks = await dbContext.ComplianceTasks
            .AsNoTracking()
            .Where(task => task.TenantId == tenantContext.TenantId)
            .ToArrayAsync(cancellationToken);

        var evidenceStatusCounts = await dbContext.EvidenceItems
            .AsNoTracking()
            .Where(evidence => evidence.TenantId == tenantContext.TenantId)
            .GroupBy(evidence => evidence.Status)
            .Select(group => new { Status = group.Key.ToString(), Count = group.Count() })
            .ToDictionaryAsync(group => group.Status, group => group.Count, cancellationToken);

        var assessments = await dbContext.Assessments
            .AsNoTracking()
            .Include(assessment => assessment.Controls)
            .Where(assessment => assessment.TenantId == tenantContext.TenantId)
            .ToArrayAsync(cancellationToken);

        var openFlowDownGaps = await dbContext.FlowDownClauses
            .AsNoTracking()
            .Include(flowDown => flowDown.Subcontractor)
            .CountAsync(flowDown =>
                flowDown.Subcontractor != null &&
                flowDown.Subcontractor.TenantId == tenantContext.TenantId &&
                flowDown.Status != FlowDownStatus.Signed &&
                flowDown.Status != FlowDownStatus.Waived &&
                flowDown.Status != FlowDownStatus.NotApplicable,
                cancellationToken);

        var openEvidenceRequestGaps = await dbContext.SubcontractorEvidenceRequests
            .AsNoTracking()
            .CountAsync(request =>
                request.TenantId == tenantContext.TenantId &&
                request.DueDate < today &&
                request.Status != SubcontractorEvidenceRequestStatus.Satisfied &&
                request.Status != SubcontractorEvidenceRequestStatus.Cancelled,
                cancellationToken);

        var overdueTasks = tasks.Count(task =>
            task.DueAt.HasValue &&
            task.DueAt.Value < today &&
            task.Status is not ComplianceTaskStatus.Done and not ComplianceTaskStatus.Canceled);

        var obligationStatusCounts = tasks
            .Where(task => !string.IsNullOrWhiteSpace(task.ObligationId))
            .GroupBy(task => task.Status.ToString())
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        var highRiskObligations = obligations
            .Where(obligation => obligation.RiskLevel is RiskLevel.High or RiskLevel.Critical)
            .ToArray();
        var highRiskItems = highRiskObligations
            .Select(obligation => $"Obligation: {obligation.Title}")
            .Concat(tasks
                .Where(task => task.RiskLevel is RiskLevel.High or RiskLevel.Critical)
                .Select(task => $"Task: {task.Title}"))
            .Take(20)
            .ToArray();

        var controls = assessments.SelectMany(assessment => assessment.Controls).ToArray();
        var snapshot = new ComplianceStatusReportSnapshotDto(
            generatedAt,
            obligations.Length,
            highRiskObligations.Length,
            overdueTasks,
            obligationStatusCounts,
            evidenceStatusCounts,
            assessments.Length,
            controls.Count(control => control.ImplementationStatus == ControlImplementationStatus.Implemented),
            controls.Length,
            openFlowDownGaps + openEvidenceRequestGaps,
            highRiskItems);
        var exportHtml = BuildHtml(snapshot);

        var entity = new ReportEntity
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            Type = ReportType.ComplianceStatus,
            IdempotencyKey = identity?.Key,
            RequestFingerprint = identity?.Fingerprint,
            Title = "Compliance status report",
            Status = ReportStatus.Complete,
            GeneratedAt = generatedAt,
            GeneratedByUserId = actorUserId,
            SnapshotJson = JsonSerializer.Serialize(snapshot, JsonOptions),
            ExportHtml = exportHtml,
            CreatedAt = generatedAt,
            CreatedByUserId = actorUserId
        };

        entity.Obligations = tenantObligationIds
            .Select(obligationId => new ReportObligationEntity
            {
                ReportId = entity.Id,
                ObligationId = obligationId
            })
            .ToArray();

        ApplyInitialClassification(entity, classification);
        dbContext.Reports.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity, snapshot);
    }

    private void ApplyInitialClassification(ReportEntity entity, ContentClassificationRequest? classification)
    {
        if (classification is not null) ClassificationMetadata.Apply(entity, classification);
        dbContext.ContentClassificationHistory.Add(ClassificationMetadata.History(entity, entity.TenantId,
            "Report", entity.GeneratedByUserId, entity.GeneratedAt));
    }

    private static void EnsureOutputClassification(ContentClassificationRequest? selection, IEnumerable<EvidenceItemEntity> evidence)
    {
        if (selection is null) return; // Internal repository callers supply their own trusted snapshot classification.
        foreach (var item in evidence)
        {
            var permitted = item.Classification switch
            {
                ContentClassification.Unclassified => true,
                ContentClassification.Fci => selection.Classification is ContentClassification.Fci or ContentClassification.Cui,
                ContentClassification.Cui => selection.Classification == ContentClassification.Cui,
                ContentClassification.SyntheticCui => selection.Classification == ContentClassification.SyntheticCui,
                _ => false
            };
            if (!permitted)
                throw new ContentClassificationValidationException("Report classification cannot downgrade the classification of included evidence.");
        }
    }

    public async Task<CmmcReadinessReportDto?> GenerateCmmcReadinessReportAsync(
        Guid assessmentId,
        Guid actorUserId,
        bool includeEvidenceLinks,
        CancellationToken cancellationToken = default, Gccs.Application.Common.ContentClassificationRequest? classification = null,
        CmmcReportRequestIdentity? identity = null)
    {
        if (identity is not null)
        {
            // Hold the lock until report, creation audit and provenance commit together.
            await AcquireReportLockAsync("cmmc-readiness", identity.Key, cancellationToken);
            var existing = await dbContext.Reports.AsNoTracking()
                .Include(report => report.CurrentClassification)
                .SingleOrDefaultAsync(report => report.TenantId == tenantContext.TenantId &&
                    report.Type == ReportType.CmmcReadiness && report.IdempotencyKey == identity.Key,
                    cancellationToken);
            if (existing is not null)
            {
                if (existing.GeneratedByUserId != actorUserId || existing.RequestFingerprint != identity.Fingerprint)
                    throw new CmmcReportConflictException();

                await EnsureReportUsableAsync(existing.Id, cancellationToken);
                var stored = JsonSerializer.Deserialize<CmmcReadinessSnapshotDto>(existing.SnapshotJson, JsonOptions)
                    ?? throw new InvalidOperationException("The stored CMMC readiness snapshot is invalid.");
                // CMMC links live inside the snapshot, outside the evidence package join table.
                var linkedIds = stored.EvidenceLinks.Select(link => link.EvidenceItemId).Distinct().ToArray();
                var linked = await LoadReportableEvidenceAsync(linkedIds, actorUserId, cancellationToken);
                if (linked.Count != linkedIds.Length)
                    return null;
                EnsureOutputClassification(classification, linked.Values);
                return CmmcResult(existing, stored) with { IsReplay = true };
            }
        }

        var assessment = await dbContext.Assessments
            .AsNoTracking()
            .Include(candidate => candidate.Controls)
            .SingleOrDefaultAsync(
                candidate => candidate.Id == assessmentId && candidate.TenantId == tenantContext.TenantId,
                cancellationToken);
        if (assessment is null)
        {
            return null;
        }

        var generatedAt = DateTimeOffset.UtcNow;
        var tenantName = await dbContext.Tenants
            .AsNoTracking()
            .Where(tenant => tenant.Id == tenantContext.TenantId)
            .Select(tenant => tenant.Name)
            .SingleOrDefaultAsync(cancellationToken) ?? "Current tenant";
        var scopedControls = await QueryControlsForLevel(assessment.Level)
            .OrderBy(control => control.Family)
            .ThenBy(control => control.Id)
            .ToArrayAsync(cancellationToken);
        var statusLookup = assessment.Controls.ToDictionary(control => control.ControlId, StringComparer.OrdinalIgnoreCase);
        var controlRows = scopedControls.Select(control =>
        {
            statusLookup.TryGetValue(control.Id, out var status);
            return new CmmcControlReportRow(
                control,
                status?.ImplementationStatus ?? ControlImplementationStatus.NotStarted,
                status?.Result ?? AssessmentResult.NotAssessed,
                ReadGuidArray(status?.EvidenceItemIdsJson ?? "[]"));
        }).ToArray();
        var evidenceIds = controlRows.SelectMany(row => row.EvidenceItemIds).Distinct().ToArray();
        var reportEvidence = await LoadReportableEvidenceAsync(evidenceIds, actorUserId, cancellationToken);
        EnsureOutputClassification(classification, reportEvidence.Values);
        var evidenceStatusByControl = BuildEvidenceStatusByControl(controlRows, reportEvidence);
        var progress = controlRows
            .GroupBy(row => row.Control.Family)
            .Select(group => new CmmcFamilyProgressDto(
                group.Key,
                group.Count(),
                group.Count(row => row.Status == ControlImplementationStatus.Implemented),
                group.Count(row => row.Status == ControlImplementationStatus.PartiallyImplemented),
                group.Count(row => row.Status == ControlImplementationStatus.NotStarted),
                group.Count(row => row.Status == ControlImplementationStatus.NeedsReview),
                group.Count(row => row.Status == ControlImplementationStatus.NotApplicable)))
            .OrderBy(item => item.Family)
            .ToArray();
        var controlStatuses = controlRows
            .Select(row => new CmmcReportControlStatusDto(
                row.Control.Id,
                row.Control.Family,
                row.Control.Title,
                row.Status,
                row.Result,
                evidenceStatusByControl.GetValueOrDefault(row.Control.Id, "Missing"),
                row.Control.SourceName,
                row.Control.SourceUrl,
                row.Control.SourceLastReviewedAt))
            .ToArray();
        var gaps = controlRows
            .Where(row => row.Status is ControlImplementationStatus.NotStarted or ControlImplementationStatus.PartiallyImplemented or ControlImplementationStatus.NeedsReview)
            .Select(row => new CmmcControlGapDto(
                row.Control.Id,
                row.Control.Family,
                row.Control.Title,
                row.Status,
                row.Result))
            .ToArray();
        var prioritizedGaps = controlRows
            .Select(row =>
            {
                statusLookup.TryGetValue(row.Control.Id, out var status);
                var evidenceStatus = evidenceStatusByControl.GetValueOrDefault(row.Control.Id, "Missing");
                var priority = CalculateReportGapPriority(row, evidenceStatus);
                return new CmmcReportGapPriorityDto(
                    row.Control.Id,
                    row.Control.Family,
                    row.Control.Title,
                    priority,
                    BuildReportGapReasons(row, evidenceStatus, status),
                    evidenceStatus);
            })
            .Where(row => row.Priority != CmmcGapPriority.Low)
            .OrderBy(row => ReportGapPriorityRank(row.Priority))
            .ThenBy(row => row.Family)
            .ThenBy(row => row.ControlId)
            .ToArray();
        var poamItems = await dbContext.PoamItems
            .AsNoTracking()
            .Where(item =>
                item.TenantId == tenantContext.TenantId &&
                item.AssessmentId == assessment.Id &&
                item.Status != PoamStatus.Closed &&
                item.Status != PoamStatus.AcceptedRisk)
            .OrderBy(item => item.TargetCompletionAt)
            .Select(item => new CmmcReportPoamItemDto(
                item.Id,
                item.ControlId,
                item.Weakness,
                item.RiskLevel,
                item.Status,
                item.TargetCompletionAt))
            .ToArrayAsync(cancellationToken);
        var evidenceLinks = includeEvidenceLinks
            ? BuildEvidenceLinks(controlRows, reportEvidence)
            : [];
        var responsibilityMatrix = controlRows
            .Select(row =>
            {
                statusLookup.TryGetValue(row.Control.Id, out var status);
                return new CmmcReportResponsibilityRowDto(
                    row.Control.Id,
                    row.Control.Family,
                    status?.ResponsibilityType ?? ControlResponsibilityType.Organization,
                    string.IsNullOrWhiteSpace(status?.OwnerFunction) ? assessment.OwnerFunction : status.OwnerFunction,
                    status?.ResponsibilityProvider,
                    status?.ResponsibilityNotes ?? string.Empty);
            })
            .ToArray();
        var sourceReferences = controlRows
            .Select(row => new CmmcReportSourceReferenceDto(
                row.Control.Id,
                row.Control.SourceName,
                row.Control.SourceUrl,
                row.Control.SourceLastReviewedAt,
                row.Control.SourceConfidence))
            .ToArray();
        var affirmations = await dbContext.AnnualAffirmations
            .AsNoTracking()
            .Where(affirmation => affirmation.TenantId == tenantContext.TenantId)
            .OrderBy(affirmation => affirmation.DueAt)
            .Select(affirmation => new CmmcReportAffirmationDto(
                affirmation.Id,
                affirmation.Level,
                affirmation.DueAt,
                affirmation.SubmittedAt,
                affirmation.Status))
            .ToArrayAsync(cancellationToken);
        var historyCount = await dbContext.Reports
            .AsNoTracking()
            .CountAsync(
                report => report.TenantId == tenantContext.TenantId && report.Type == ReportType.CmmcReadiness,
                cancellationToken) + 1;
        var snapshot = new CmmcReadinessSnapshotDto(
            assessment.Id,
            assessment.Name,
            tenantName,
            assessment.Level,
            assessment.Framework,
            generatedAt,
            actorUserId,
            progress,
            controlStatuses,
            gaps,
            prioritizedGaps,
            poamItems,
            evidenceLinks,
            responsibilityMatrix,
            sourceReferences,
            affirmations,
            historyCount);
        var exportHtml = BuildHtml(snapshot);
        var entity = new ReportEntity
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            Type = ReportType.CmmcReadiness,
            IdempotencyKey = identity?.Key,
            RequestFingerprint = identity?.Fingerprint,
            Title = $"CMMC readiness report - {assessment.Name}",
            Status = ReportStatus.Complete,
            GeneratedAt = generatedAt,
            GeneratedByUserId = actorUserId,
            SnapshotJson = JsonSerializer.Serialize(snapshot, JsonOptions),
            ExportHtml = exportHtml,
            CreatedAt = generatedAt,
            CreatedByUserId = actorUserId
        };

        ApplyInitialClassification(entity, classification);
        dbContext.Reports.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return CmmcResult(entity, snapshot);
    }

    private static CmmcReadinessReportDto CmmcResult(ReportEntity entity, CmmcReadinessSnapshotDto snapshot) =>
        new(entity.Id, entity.TenantId, entity.Type, entity.Status, entity.Title,
            snapshot.GeneratedAt, entity.GeneratedByUserId, snapshot, entity.ExportHtml)
        {
            Classification = ClassificationMetadata.Read(entity.CurrentClassification ?? (IClassifiedContentEntity)entity)
        };

    public async Task<SprsReadinessReportDto> SaveSprsReadinessReportAsync(
        SprsReadinessSnapshotDto snapshot,
        string assessmentName,
        Guid actorUserId,
        ContentClassificationRequest classification,
        string idempotencyKey,
        string requestFingerprint,
        CancellationToken cancellationToken = default)
    {
        var assessmentBelongsToTenant = await dbContext.Assessments
            .AsNoTracking()
            .AnyAsync(
                assessment => assessment.Id == snapshot.AssessmentId && assessment.TenantId == tenantContext.TenantId,
                cancellationToken);
        if (!assessmentBelongsToTenant)
        {
            throw new InvalidOperationException("The SPRS readiness snapshot assessment is outside the current tenant.");
        }

        var generatedAt = snapshot.GeneratedAt;
        var exportHtml = BuildSprsReadinessHtml(snapshot);
        var entity = new ReportEntity
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.TenantId,
            Type = ReportType.SprsReadiness,
            Title = $"SPRS readiness report - {assessmentName}",
            Status = ReportStatus.Complete,
            GeneratedAt = generatedAt,
            GeneratedByUserId = actorUserId,
            SnapshotJson = JsonSerializer.Serialize(snapshot, JsonOptions),
            ExportHtml = exportHtml,
            IdempotencyKey = idempotencyKey,
            RequestFingerprint = requestFingerprint,
            CreatedAt = generatedAt,
            CreatedByUserId = actorUserId
        };

        ApplyInitialClassification(entity, classification);
        dbContext.Reports.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new SprsReadinessReportDto(
            entity.Id,
            entity.TenantId,
            entity.Type,
            entity.Status,
            entity.Title,
            entity.GeneratedAt,
            entity.GeneratedByUserId,
            snapshot,
            entity.ExportHtml)
        {
            Classification = ClassificationMetadata.Read(entity.CurrentClassification ?? (IClassifiedContentEntity)entity)
        };
    }

    internal async Task<ReportEntity?> FindReplayAsync(
        ReportType type, Guid actorUserId, ReportRequestIdentity? identity, CancellationToken cancellationToken,
        ContentClassificationRequest? packageClassification = null)
    {
        if (identity is null) return null;

        // The application transaction holds this lock through creation, audit and provenance.
        await AcquireReportLockAsync(type.ToString(), identity.Key, cancellationToken);
        var existing = await dbContext.Reports.AsNoTracking()
            .Include(report => report.CurrentClassification)
            .SingleOrDefaultAsync(report => report.TenantId == tenantContext.TenantId &&
                report.Type == type && report.IdempotencyKey == identity.Key, cancellationToken);
        if (existing is null) return null;
        if (existing.GeneratedByUserId != actorUserId || existing.RequestFingerprint != identity.Fingerprint)
            throw new ReportRequestConflictException();

        await EnsureReportUsableAsync(existing.Id, cancellationToken, packageClassification);
        return existing;
    }

    public Task AcquireSprsReadinessIdempotencyLockAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        AcquireReportLockAsync("sprs-readiness", idempotencyKey, cancellationToken);

    private async Task AcquireReportLockAsync(string operation, string idempotencyKey, CancellationToken cancellationToken)
    {
        if (!string.Equals(
                dbContext.Database.ProviderName,
                "Npgsql.EntityFrameworkCore.PostgreSQL",
                StringComparison.Ordinal))
        {
            return;
        }

        var lockScope = $"{tenantContext.TenantId:N}:{operation}:{idempotencyKey}";
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockScope}, 0))",
            cancellationToken);
    }

    public async Task<ExistingSprsReadinessReportDto?> FindSprsReadinessByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.Reports
            .AsNoTracking()
            .Include(report => report.CurrentClassification)
            .SingleOrDefaultAsync(
                report => report.TenantId == tenantContext.TenantId &&
                    report.Type == ReportType.SprsReadiness &&
                    report.IdempotencyKey == idempotencyKey,
                cancellationToken);
        if (entity is null || string.IsNullOrWhiteSpace(entity.RequestFingerprint))
        {
            return null;
        }

        await EnsureReportUsableAsync(entity.Id, cancellationToken);
        var snapshot = JsonSerializer.Deserialize<SprsReadinessSnapshotDto>(entity.SnapshotJson, JsonOptions) ??
            throw new InvalidOperationException("The stored SPRS readiness report snapshot is invalid.");
        return new ExistingSprsReadinessReportDto(
            entity.RequestFingerprint,
            new SprsReadinessReportDto(
                entity.Id,
                entity.TenantId,
                entity.Type,
                entity.Status,
                entity.Title,
                entity.GeneratedAt,
                entity.GeneratedByUserId,
                snapshot,
                entity.ExportHtml,
                IsReplay: true)
            {
                Classification = ClassificationMetadata.Read(
                    entity.CurrentClassification ?? (IClassifiedContentEntity)entity)
            });
    }

    private static string BuildSprsReadinessHtml(SprsReadinessSnapshotDto snapshot)
    {
        static string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
        var rows = string.Join(string.Empty, snapshot.UnresolvedControls.Select(control =>
            $"<li><strong>{Encode(control.RequirementId)}</strong> - {Encode(control.Title)}; " +
            $"evidence {Encode(control.EvidenceStatus)}; POA&amp;M references {control.PoamItemIds.Count}</li>"));
        return $"""
            <!doctype html><html><head><meta charset="utf-8"><title>{Encode(snapshot.AssessmentName)} SPRS readiness report</title></head>
            <body><h1>SPRS readiness report</h1><p><strong>{Encode(snapshot.SubmissionStatement)}</strong></p>
            <p>Score {snapshot.Score} of {snapshot.MaximumScore}; deductions {snapshot.TotalDeduction}; scoring rule {Encode(snapshot.RuleSetVersion)}.</p>
            <p>Assessment date {snapshot.AssessmentDate:yyyy-MM-dd}; generated {snapshot.GeneratedAt:O}; status {Encode(snapshot.ArtifactStatus)}.</p>
            <h2>Unresolved controls</h2><ul>{rows}</ul><p>{Encode(ReportArtifactLanguage.WorkflowGuidanceDisclaimer)}</p></body></html>
            """;
    }

    private static ComplianceStatusReportDto ToDto(ReportEntity entity, ComplianceStatusReportSnapshotDto snapshot) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.Type,
            entity.Status,
            entity.Title,
            entity.GeneratedAt,
            entity.GeneratedByUserId,
            snapshot,
            entity.ExportHtml) { Classification = ClassificationMetadata.Read(entity.CurrentClassification ?? (IClassifiedContentEntity)entity) };

    private static EvidencePackageReportDto ToDto(ReportEntity entity, EvidencePackageManifestDto manifest) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.Type,
            entity.Status,
            entity.Title,
            entity.GeneratedAt,
            entity.GeneratedByUserId,
            manifest,
            entity.ExportHtml) { Classification = ClassificationMetadata.Read(entity.CurrentClassification ?? (IClassifiedContentEntity)entity) };

    private static SubcontractorComplianceReportDto ToDto(ReportEntity entity, SubcontractorComplianceSnapshotDto snapshot) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.Type,
            entity.Status,
            entity.Title,
            entity.GeneratedAt,
            entity.GeneratedByUserId,
            snapshot,
            entity.ExportHtml) { Classification = ClassificationMetadata.Read(entity.CurrentClassification ?? (IClassifiedContentEntity)entity) };

    private async Task EnsureReportUsableAsync(Guid reportId, CancellationToken cancellationToken,
        ContentClassificationRequest? packageClassification = null)
    {
        var report = await dbContext.Reports.AsNoTracking().Include(r => r.CurrentClassification).SingleAsync(
            r => r.Id == reportId && r.TenantId == tenantContext.TenantId, cancellationToken);
        IClassifiedContentEntity handling = report.CurrentClassification ?? (IClassifiedContentEntity)report;
        ContentClassificationPolicy.EnsureProcessable(handling.Classification, "Report access");
        await dataHandlingModePolicy.EnsureAllowedAsync(new TenantDataHandlingModePolicyRequest(
            TenantDataHandlingWorkflow.Report,
            ContainsRealCui: handling.Classification == ContentClassification.Cui,
            ContainsSyntheticCui: handling.Classification == ContentClassification.SyntheticCui,
            EntityType: "Report", EntityId: reportId.ToString()), tenantContext.UserId, cancellationToken);
        var evidenceIds = dbContext.Set<ReportEvidenceEntity>().Where(link => link.ReportId == reportId).Select(link => link.EvidenceItemId);
        var evidence = await dbContext.EvidenceItems.AsNoTracking()
            .Where(item => item.TenantId == tenantContext.TenantId && evidenceIds.Contains(item.Id)).ToArrayAsync(cancellationToken);
        EnsureOutputClassification(packageClassification, evidence);
        foreach (var item in evidence)
        {
            ContentClassificationPolicy.EnsureProcessable(item.Classification, "Report access");
            await EnsureEvidenceAllowedForReportAsync(item, tenantContext.UserId, cancellationToken);
        }
    }

    private Task EnsureEvidenceAllowedForReportAsync(
        EvidenceItemEntity evidence,
        Guid actorUserId,
        CancellationToken cancellationToken) =>
        dataHandlingModePolicy.EnsureAllowedAsync(
            new TenantDataHandlingModePolicyRequest(
                TenantDataHandlingWorkflow.Report,
                ContainsRealCui: evidence.Classification is ContentClassification.Cui,
                ContainsSyntheticCui: evidence.Classification is ContentClassification.SyntheticCui,
                ClassificationConfirmed: evidence.Classification is not ContentClassification.Unknown,
                ApprovalChecksPassed: evidence.Classification is not ContentClassification.SyntheticCui ||
                    (evidence.ClassificationIsApprovedDemoContent &&
                     evidence.ClassificationSource is ContentClassificationSource.ImportedDemoSeed),
                EntityType: "EvidenceItem",
                EntityId: evidence.Id.ToString()),
            actorUserId,
            cancellationToken);

    private static string BuildHtml(ComplianceStatusReportSnapshotDto snapshot)
    {
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>Compliance status report</title></head><body>");
        html.Append("<h1>Compliance status report</h1>");
        html.Append("<p>").Append(ReportArtifactLanguage.WorkflowGuidanceDisclaimer).Append("</p>");
        html.Append("<p>Generated at ").Append(snapshot.GeneratedAt.ToString("O")).Append("</p>");
        html.Append("<ul>");
        html.Append("<li>Total obligations: ").Append(snapshot.TotalObligations).Append("</li>");
        html.Append("<li>High-risk obligations: ").Append(snapshot.HighRiskObligations).Append("</li>");
        html.Append("<li>Overdue tasks: ").Append(snapshot.OverdueTasks).Append("</li>");
        html.Append("<li>CMMC controls: ").Append(snapshot.CmmcControlsImplemented).Append(" of ").Append(snapshot.CmmcControlsTotal).Append("</li>");
        html.Append("<li>Subcontractor gaps: ").Append(snapshot.SubcontractorGaps).Append("</li>");
        html.Append("</ul>");
        html.Append("</body></html>");
        return html.ToString();
    }

    private static string BuildHtml(CmmcReadinessSnapshotDto snapshot)
    {
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>CMMC readiness report</title></head><body>");
        html.Append("<h1>CMMC readiness report</h1>");
        html.Append("<p>").Append(ReportArtifactLanguage.WorkflowGuidanceDisclaimer).Append("</p>");
        html.Append("<p>Draft readiness tracking only. This report is not an official assessment determination.</p>");
        html.Append("<p>Tenant: ").Append(snapshot.TenantName).Append("</p>");
        html.Append("<p>Target level: ").Append(snapshot.TargetLevel).Append("</p>");
        html.Append("<p>Control version: ").Append(snapshot.ControlVersion).Append("</p>");
        html.Append("<p>Reviewer: ").Append(snapshot.ReviewerUserId).Append("</p>");
        html.Append("<p>Generated at ").Append(snapshot.GeneratedAt.ToString("O")).Append("</p>");
        html.Append("<h2>Control status and evidence</h2><ul>");
        foreach (var control in snapshot.ControlStatuses)
        {
            html.Append("<li>")
                .Append(control.ControlId)
                .Append(" - ")
                .Append(control.Status)
                .Append(" - evidence ")
                .Append(control.EvidenceStatus)
                .Append("</li>");
        }

        html.Append("</ul>");
        html.Append("<h2>Prioritized gaps</h2><ul>");
        foreach (var gap in snapshot.PrioritizedGaps)
        {
            html.Append("<li>")
                .Append(gap.ControlId)
                .Append(" - ")
                .Append(gap.Priority)
                .Append(" - ")
                .Append(string.Join("|", gap.ReasonCodes))
                .Append("</li>");
        }

        html.Append("</ul>");
        html.Append("<h2>Responsibility matrix</h2><ul>");
        foreach (var row in snapshot.ResponsibilityMatrix)
        {
            html.Append("<li>")
                .Append(row.ControlId)
                .Append(" - ")
                .Append(row.ResponsibilityType)
                .Append(" - ")
                .Append(row.OwnerFunction)
                .Append(" - ")
                .Append(row.Provider ?? "Internal")
                .Append("</li>");
        }

        html.Append("</ul>");
        html.Append("<h2>Source references</h2><ul>");
        foreach (var source in snapshot.SourceReferences)
        {
            html.Append("<li>")
                .Append(source.ControlId)
                .Append(" - ")
                .Append(source.SourceName)
                .Append(" - ")
                .Append(source.SourceUrl)
                .Append(" - reviewed ")
                .Append(source.LastReviewedAt.ToString("O"))
                .Append("</li>");
        }

        html.Append("</ul>");
        html.Append("<p>Open gaps: ").Append(snapshot.OpenGaps.Count).Append("</p>");
        html.Append("<p>Open POA&M items: ").Append(snapshot.OpenPoamItems.Count).Append("</p>");
        html.Append("</body></html>");
        return html.ToString();
    }

    private static string BuildHtml(EvidencePackageManifestDto manifest)
    {
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>Evidence package</title></head><body>");
        html.Append("<h1>").Append(manifest.Title).Append("</h1>");
        html.Append("<p>").Append(ReportArtifactLanguage.WorkflowGuidanceDisclaimer).Append("</p>");
        html.Append("<p>Generated at ").Append(manifest.GeneratedAt.ToString("O")).Append("</p>");
        html.Append("<p>Evidence items: ").Append(manifest.Items.Count).Append("</p>");
        html.Append("<ul>");
        foreach (var item in manifest.Items)
        {
            html.Append("<li>")
                .Append(item.Title)
                .Append(" - ")
                .Append(item.Type)
                .Append(" - ")
                .Append(item.Status)
                .Append("</li>");
        }

        html.Append("</ul>");
        html.Append("</body></html>");
        return html.ToString();
    }

    private static string BuildCsv(SubcontractorComplianceSnapshotDto snapshot)
    {
        var csv = new StringBuilder();
        csv.AppendLine("subcontractorId,name,status,cmmcStatus,insuranceExpiresAt,ndaStatus,flowDownStatuses,missingEvidenceRequests,overdueEvidenceRequests");
        foreach (var row in snapshot.Rows)
        {
            csv.AppendLine(string.Join(
                ',',
                EscapeCsv(row.SubcontractorId.ToString()),
                EscapeCsv(row.Name),
                EscapeCsv(row.Status.ToString()),
                EscapeCsv(row.CmmcStatus),
                EscapeCsv(row.InsuranceExpiresAt?.ToString("O") ?? string.Empty),
                EscapeCsv(row.NdaStatus),
                EscapeCsv(string.Join('|', row.FlowDowns.Select(flowDown => $"{flowDown.ClauseNumber}:{flowDown.Status}"))),
                row.EvidenceRequests.Count(request => request.IsMissing).ToString(),
                row.EvidenceRequests.Count(request => request.IsOverdue).ToString()));
        }

        return csv.ToString();
    }

    private static string EscapeCsv(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;

    private IQueryable<ControlEntity> QueryControlsForLevel(CmmcLevel level)
    {
        var controls = dbContext.Controls.AsNoTracking();
        return level switch
        {
            CmmcLevel.Level1 => controls.Where(control => control.CmmcLevel == CmmcLevel.Level1),
            CmmcLevel.Level2 => controls.Where(control => control.CmmcLevel == CmmcLevel.Level1 || control.CmmcLevel == CmmcLevel.Level2),
            _ => controls
        };
    }

    private async Task<IReadOnlyDictionary<Guid, EvidenceItemEntity>> LoadReportableEvidenceAsync(
        Guid[] evidenceIds,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        if (evidenceIds.Length == 0)
        {
            return new Dictionary<Guid, EvidenceItemEntity>();
        }

        var evidence = await dbContext.EvidenceItems
            .AsNoTracking()
            .Where(item => item.TenantId == tenantContext.TenantId && evidenceIds.Contains(item.Id))
            .ToArrayAsync(cancellationToken);
        foreach (var item in evidence)
        {
            await EnsureEvidenceAllowedForReportAsync(item, actorUserId, cancellationToken);
            ContentClassificationPolicy.EnsureProcessable(item.Classification, "CMMC readiness report generation");
        }

        return evidence.ToDictionary(item => item.Id);
    }

    private static IReadOnlyList<CmmcReportEvidenceLinkDto> BuildEvidenceLinks(
        IEnumerable<CmmcControlReportRow> controlRows,
        IReadOnlyDictionary<Guid, EvidenceItemEntity> evidence)
    {
        var pairs = controlRows
            .SelectMany(row => row.EvidenceItemIds.Select(id => new { EvidenceItemId = id, row.Control.Id }))
            .ToArray();
        return pairs
            .Where(pair => evidence.ContainsKey(pair.EvidenceItemId))
            .Select(pair => new CmmcReportEvidenceLinkDto(
                pair.EvidenceItemId,
                evidence[pair.EvidenceItemId].Name,
                pair.Id))
            .ToArray();
    }

    private static IReadOnlyDictionary<string, string> BuildEvidenceStatusByControl(
        IEnumerable<CmmcControlReportRow> controlRows,
        IReadOnlyDictionary<Guid, EvidenceItemEntity> evidence)
    {
        var pairs = controlRows
            .SelectMany(row => row.EvidenceItemIds.Select(id => new { EvidenceItemId = id, row.Control.Id }))
            .ToArray();
        if (pairs.Length == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        return pairs
            .Where(pair => evidence.ContainsKey(pair.EvidenceItemId))
            .GroupBy(pair => pair.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => SummarizeReportEvidenceStatus(
                    group.Select(pair => evidence[pair.EvidenceItemId].Status.ToString()).ToArray()),
                StringComparer.OrdinalIgnoreCase);
    }

    private static string SummarizeReportEvidenceStatus(IReadOnlyCollection<string> statuses)
    {
        if (statuses.Contains("Approved", StringComparer.OrdinalIgnoreCase))
        {
            return "Approved";
        }

        if (statuses.Contains("Submitted", StringComparer.OrdinalIgnoreCase))
        {
            return "Submitted";
        }

        if (statuses.Contains("Draft", StringComparer.OrdinalIgnoreCase))
        {
            return "Draft";
        }

        return statuses.Count == 0 ? "Missing" : string.Join("/", statuses.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(status => status));
    }

    private static CmmcGapPriority CalculateReportGapPriority(CmmcControlReportRow row, string evidenceStatus)
    {
        if (row.Status == ControlImplementationStatus.NeedsReview || row.Result == AssessmentResult.NotAssessed)
        {
            return CmmcGapPriority.NeedsReview;
        }

        if ((row.Status == ControlImplementationStatus.NotStarted || row.Result == AssessmentResult.NotMet) &&
            row.Control.CmmcLevel is CmmcLevel.Level2 or CmmcLevel.Level3 &&
            !string.Equals(evidenceStatus, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            return CmmcGapPriority.Critical;
        }

        if (row.Status == ControlImplementationStatus.PartiallyImplemented || row.Result == AssessmentResult.NotMet)
        {
            return CmmcGapPriority.High;
        }

        if (!string.Equals(evidenceStatus, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            return CmmcGapPriority.Medium;
        }

        return CmmcGapPriority.Low;
    }

    private static IReadOnlyList<string> BuildReportGapReasons(CmmcControlReportRow row, string evidenceStatus, ControlAssessmentEntity? status)
    {
        var reasons = new List<string>();
        if (row.Status is ControlImplementationStatus.NeedsReview || row.Result is AssessmentResult.NotAssessed)
        {
            reasons.Add("needs-review");
        }

        if (row.Status is ControlImplementationStatus.NotStarted or ControlImplementationStatus.PartiallyImplemented || row.Result == AssessmentResult.NotMet)
        {
            reasons.Add("control-status-gap");
        }

        if (!string.Equals(evidenceStatus, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            reasons.Add("evidence-status-gap");
        }

        if (row.Control.CmmcLevel is CmmcLevel.Level2 or CmmcLevel.Level3)
        {
            reasons.Add("cui-relevant");
        }

        if (status?.IsInherited == true)
        {
            reasons.Add("inherited-control");
        }

        return reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static int ReportGapPriorityRank(CmmcGapPriority priority) =>
        priority switch
        {
            CmmcGapPriority.Critical => 0,
            CmmcGapPriority.High => 1,
            CmmcGapPriority.Medium => 2,
            CmmcGapPriority.NeedsReview => 3,
            CmmcGapPriority.Low => 4,
            _ => 5
        };

    private static IReadOnlyList<Guid> ReadGuidArray(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Guid[]>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task VerifyScopeAsync(IReadOnlyList<Guid> contracts, IReadOnlyList<Guid> suppliers, CancellationToken ct)
    {
        if (contracts.Count > 0 && await dbContext.Contracts.CountAsync(
                x => x.TenantId == tenantContext.TenantId && contracts.Contains(x.Id), ct) != contracts.Count)
            throw new ReportScopeNotFoundException();
        if (suppliers.Count > 0 && await dbContext.Subcontractors.CountAsync(
                x => x.TenantId == tenantContext.TenantId && suppliers.Contains(x.Id), ct) != suppliers.Count)
            throw new ReportScopeNotFoundException();
    }

    private static IReadOnlyList<string> NormalizeStrings(IEnumerable<string>? values) =>
        values?
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToArray() ?? [];

    private static IReadOnlyList<Guid> NormalizeGuids(IEnumerable<Guid>? values) =>
        values?
            .Where(value => value != Guid.Empty)
            .Distinct()
            .Order()
            .ToArray() ?? [];

    private sealed record CmmcControlReportRow(
        ControlEntity Control,
        ControlImplementationStatus Status,
        AssessmentResult Result,
        IReadOnlyList<Guid> EvidenceItemIds);
}
