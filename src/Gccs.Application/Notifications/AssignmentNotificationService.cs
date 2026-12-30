using Gccs.Application.Audit;
using Gccs.Domain.Audit;

namespace Gccs.Application.Notifications;

public sealed class AssignmentNotificationService(
    IAssignmentNotificationRepository repository,
    IAuditEventWriter auditEventWriter, IEvidenceRenewalNotifications? renewals = null)
{
    public async Task<IReadOnlyList<NotificationCenterItemDto>> ListCurrentUserAsync(
        Guid tenantId,
        Guid userId,
        CancellationToken cancellationToken = default, bool includeRenewals = false)
    {
        var existing = await repository.ListCurrentUserAsync(tenantId, userId, cancellationToken);
        if (!includeRenewals || renewals == null) return existing;
        var alerts = await renewals.InboxAsync(tenantId, userId, null, cancellationToken);
        return existing.Concat(alerts).OrderByDescending(n => n.AttemptedAt).ToArray();
    }

    public async Task<NotificationCenterItemDto?> MarkReadAsync(
        Guid tenantId,
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default, bool includeRenewals = false)
    {
        var item = await repository.MarkReadAsync(tenantId, userId, notificationId, cancellationToken);
        if (item == null && includeRenewals && renewals != null)
            return (await renewals.InboxAsync(tenantId, userId, notificationId, cancellationToken)).SingleOrDefault();
        if (item is not null)
        {
            await auditEventWriter.WriteAsync(
                tenantId,
                userId,
                AuditAction.Updated,
                "Notification",
                notificationId.ToString(),
                "Notification was marked read.",
                new Dictionary<string, string>
                {
                    ["category"] = item.Category,
                    ["sourceType"] = item.SourceType,
                    ["sourceTaskId"] = item.SourceTaskId.ToString()
                },
                cancellationToken);
        }

        return item;
    }
}
