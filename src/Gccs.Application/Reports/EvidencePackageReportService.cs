using Gccs.Application.Audit;
using Gccs.Application.Ai;
using Gccs.Application.Common;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;

namespace Gccs.Application.Reports;

public sealed class EvidencePackageReportService(
    IReportRepository repository,
    IAuditEventWriter auditEventWriter,
    TenantDataHandlingModePolicyService dataHandlingModePolicy,
    IApplicationTransaction transaction, ContentClassificationPolicy classificationPolicy,
    AiOutputReviewService? aiOutputReview = null)
{
    public Task<EvidencePackageReportDto> GenerateAsync(
        EvidencePackageGenerateRequest request,
        Guid actorUserId,
        bool includeDraftOrRejectedEvidence,
        CancellationToken cancellationToken = default, ContentClassificationRequest? classification = null,
        string? idempotencyKey = null) =>
        transaction.ExecuteAsync(async transactionCancellationToken =>
    {
        await ClassifiedWorkflowValidation.ConfirmAsync(classificationPolicy, classification, TenantDataHandlingWorkflow.Report, actorUserId, transactionCancellationToken);
        await dataHandlingModePolicy.EnsureAllowedAsync(
            new TenantDataHandlingModePolicyRequest(TenantDataHandlingWorkflow.Report, ContainsRealCui: false),
            actorUserId,
            transactionCancellationToken);

        var identity = ReportRequestIdentity.From(idempotencyKey, new { request, actorUserId, includeDraftOrRejectedEvidence, classification });
        var report = await repository.GenerateEvidencePackageAsync(
            request,
            actorUserId,
            includeDraftOrRejectedEvidence,
            transactionCancellationToken, classification, identity);
        if (report.IsReplay) return report;

        await auditEventWriter.WriteAsync(
            report.TenantId,
            actorUserId,
            AuditAction.Created,
            "Report",
            report.Id.ToString(),
            "Evidence package was generated.",
            new Dictionary<string, string>
            {
                ["reportType"] = report.Type.ToString(),
                ["evidenceItems"] = report.Manifest.Items.Count.ToString(),
                ["includeDraftOrRejectedEvidence"] = includeDraftOrRejectedEvidence.ToString(),
                ["obligationScopeCount"] = report.Manifest.Scope.ObligationIds.Count.ToString(),
                ["contractScopeCount"] = report.Manifest.Scope.ContractIds.Count.ToString(),
                ["controlScopeCount"] = report.Manifest.Scope.ControlIds.Count.ToString(),
                ["subcontractorScopeCount"] = report.Manifest.Scope.SubcontractorIds.Count.ToString()
            },
            transactionCancellationToken);
        if (request.AiOutputId is Guid outputId)
            await RequiredAiReview().RequireDeliverableLinkAsync(outputId, report.TenantId,
                AiDeliverableType.Report, report.Id, actorUserId, transactionCancellationToken);
        return report;
    }, cancellationToken);

    private AiOutputReviewService RequiredAiReview() => aiOutputReview ??
        throw new AiOutputReviewValidationException("aiOutputId", "AI output provenance processing is unavailable.");

    public Task<EvidencePackageReportDto?> GetAsync(
        Guid reportId,
        CancellationToken cancellationToken = default) =>
        repository.GetEvidencePackageAsync(reportId, cancellationToken);
}
