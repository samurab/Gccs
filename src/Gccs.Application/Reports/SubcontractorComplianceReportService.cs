using Gccs.Application.Audit;
using Gccs.Application.Ai;
using Gccs.Application.Common;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;

namespace Gccs.Application.Reports;

public sealed class SubcontractorComplianceReportService(
    IReportRepository repository,
    IAuditEventWriter auditEventWriter,
    TenantDataHandlingModePolicyService dataHandlingModePolicy,
    IApplicationTransaction transaction, ContentClassificationPolicy classificationPolicy,
    AiOutputReviewService? aiOutputReview = null)
{
    public Task<SubcontractorComplianceReportDto> GenerateAsync(
        Guid? contractId,
        Guid actorUserId,
        CancellationToken cancellationToken = default, ContentClassificationRequest? classification = null,
        Guid? aiOutputId = null, string? idempotencyKey = null) =>
        transaction.ExecuteAsync(async transactionCancellationToken =>
    {
        await ClassifiedWorkflowValidation.ConfirmAsync(classificationPolicy, classification, TenantDataHandlingWorkflow.Report, actorUserId, transactionCancellationToken);
        await dataHandlingModePolicy.EnsureAllowedAsync(
            new TenantDataHandlingModePolicyRequest(
                TenantDataHandlingWorkflow.Report,
                ContainsRealCui: false,
                EntityType: "Contract",
                EntityId: contractId?.ToString()),
            actorUserId,
            transactionCancellationToken);

        var identity = ReportRequestIdentity.From(idempotencyKey, new { actorUserId, classification, aiOutputId, contractId });
        var report = await repository.GenerateSubcontractorComplianceReportAsync(contractId, actorUserId, transactionCancellationToken, classification, identity);
        if (report.IsReplay) return report;

        await auditEventWriter.WriteAsync(
            report.TenantId,
            actorUserId,
            AuditAction.Created,
            "Report",
            report.Id.ToString(),
            "Subcontractor compliance report was generated.",
            new Dictionary<string, string>
            {
                ["reportType"] = report.Type.ToString(),
                ["contractId"] = contractId?.ToString() ?? string.Empty,
                ["subcontractors"] = report.Snapshot.TotalSubcontractors.ToString(),
                ["missingEvidenceRequests"] = report.Snapshot.MissingEvidenceRequests.ToString(),
                ["overdueEvidenceRequests"] = report.Snapshot.OverdueEvidenceRequests.ToString(),
                ["openFlowDowns"] = report.Snapshot.OpenFlowDowns.ToString()
            },
            transactionCancellationToken);
        if (aiOutputId is Guid outputId)
            await RequiredAiReview().RequireDeliverableLinkAsync(outputId, report.TenantId,
                AiDeliverableType.Report, report.Id, actorUserId, transactionCancellationToken);
        return report;
    }, cancellationToken);

    private AiOutputReviewService RequiredAiReview() => aiOutputReview ??
        throw new AiOutputReviewValidationException("aiOutputId", "AI output provenance processing is unavailable.");
}
