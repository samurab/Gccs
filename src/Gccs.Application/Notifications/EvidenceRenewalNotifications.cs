using Gccs.Application.Evidence;

namespace Gccs.Application.Notifications;

public interface IEvidenceRenewalNotifications
{
    Task ChangedAsync(Guid tenantId, string action, PolicyRequest? previous, CancellationToken ct);
    Task<IReadOnlyList<NotificationCenterItemDto>> InboxAsync(Guid tenantId, Guid userId, Guid? markRead, CancellationToken ct);
}

public interface IEvidenceRenewalProcessor
{
    Task<Guid[]> TenantsAsync(CancellationToken ct);
    Task ProcessAsync(Guid tenantId, CancellationToken ct);
}

public enum RenewalNoticeKind
{
    Expiring, ApprovalRequired, Reminder12h, Reminder2h, Approved, Withdrawn, TimedOut, Suspended,
    PortalApproval, PortalApproved, PortalRejected, PortalWithdrawn
}

public sealed record RenewalAlert(Guid EventId, RenewalNoticeKind Kind, DateTimeOffset? Deadline)
{
    public const string Settings = "/app#/settings";
    public static bool NeedsDecision(RenewalNoticeKind kind) =>
        kind is RenewalNoticeKind.PortalApproval or RenewalNoticeKind.ApprovalRequired or RenewalNoticeKind.Reminder12h or RenewalNoticeKind.Reminder2h;

    public string Text => Kind switch
    {
        RenewalNoticeKind.PortalApproval => $"Independent portal approval required by {Utc(Deadline)}.",
        RenewalNoticeKind.PortalApproved => "The evidence portal configuration was approved.",
        RenewalNoticeKind.PortalRejected => "The evidence portal configuration was rejected.",
        RenewalNoticeKind.PortalWithdrawn => "The evidence portal configuration request was withdrawn.",
        RenewalNoticeKind.Expiring => $"Evidence authorization expires {Utc(Deadline)}.",
        RenewalNoticeKind.ApprovalRequired => $"Independent renewal approval required by {Utc(Deadline)}.",
        RenewalNoticeKind.Reminder12h => $"Renewal reminder. Decision due {Utc(Deadline)}.",
        RenewalNoticeKind.Reminder2h => $"Final renewal reminder. Decision due {Utc(Deadline)}.",
        RenewalNoticeKind.Approved => $"Evidence authorization renewed through {Utc(Deadline)}.",
        RenewalNoticeKind.Withdrawn => "The evidence renewal request was withdrawn.",
        RenewalNoticeKind.TimedOut => "Your evidence renewal request expired without approval.",
        RenewalNoticeKind.Suspended => "Customer-held evidence integration suspended.",
        _ => throw new InvalidOperationException()
    };

    private static string Utc(DateTimeOffset? value) =>
        value!.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);

    // A delayed worker issues only the most urgent outstanding reminder.
    public static RenewalAlert? Due(AdministrationSource source, DateTimeOffset now, Guid user, Guid membership,
        bool requesterEligible)
    {
        if (source.Policy is not { } policy) return null;
        if (source.Request is { PortalUrl: not null } proposal && proposal.ProposedExpiry > now)
            return proposal.Actor != user && requesterEligible
                ? new(proposal.Id, RenewalNoticeKind.PortalApproval, proposal.ProposedExpiry) : null;
        if (policy.Mode == "PortalSetup") return null;
        if (source.Request is { PortalUrl: null } request)
        {
            var deadline = request.RequestedAt.AddHours(24);
            if (deadline <= now)
            {
                if (deadline.AddHours(24) > now && request.Actor == user && request.Membership == membership)
                    return new(request.Id, RenewalNoticeKind.TimedOut, null);
            }
            else
            {
                if (!policy.RenewalWindowOpen(now) || user == request.Actor || !requesterEligible) return null;
                var kind = deadline <= now.AddHours(2) ? RenewalNoticeKind.Reminder2h :
                    deadline <= now.AddHours(12) ? RenewalNoticeKind.Reminder12h : RenewalNoticeKind.ApprovalRequired;
                return new(request.Id, kind, deadline);
            }
        }
        return policy.RenewalWindowOpen(now) && policy.ExpiresAt > now ? new(Guid.Empty, RenewalNoticeKind.Expiring, policy.ExpiresAt) : null;
    }

    public static RenewalAlert? Transition(string? action, PolicyRequest? previous, Guid user, Guid membership)
    {
        if (action == "Suspended") return new(Guid.Empty, RenewalNoticeKind.Suspended, null);
        if (previous is null) return null;
        return action switch
        {
            "PortalApproved" when previous.Actor == user && previous.Membership == membership =>
                new(previous.Id, RenewalNoticeKind.PortalApproved, null),
            "PortalRejected" when previous.Actor == user && previous.Membership == membership =>
                new(previous.Id, RenewalNoticeKind.PortalRejected, null),
            "PortalWithdrawn" when previous.Actor != user => new(previous.Id, RenewalNoticeKind.PortalWithdrawn, null),
            "Approved" when previous.Actor == user && previous.Membership == membership =>
                new(previous.Id, RenewalNoticeKind.Approved, previous.ProposedExpiry),
            "Withdrawn" when previous.Actor != user => new(previous.Id, RenewalNoticeKind.Withdrawn, null),
            _ => null
        };
    }
}
