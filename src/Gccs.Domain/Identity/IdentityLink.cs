namespace Gccs.Domain.Identity;

// Directories are Entra tenants. TenantId is the contractor workspace.
public sealed record IdentityLinkPlan(Guid CaseId, Guid TenantId, Guid WorkforceDirectoryId,
    Guid OwnerId, Guid CustomerDirectoryId, Guid CustomerId, Guid ReviewerId)
{
    public bool Valid =>
        !new[] { CaseId, TenantId, WorkforceDirectoryId, OwnerId, CustomerDirectoryId, CustomerId, ReviewerId }.Contains(Guid.Empty)
        && WorkforceDirectoryId != CustomerDirectoryId && OwnerId != CustomerId
        && ReviewerId != OwnerId && ReviewerId != CustomerId;
}

public enum LinkStep { Requested = 1, Confirmed, Approved, Revoked }

public sealed record LinkEvent(IdentityLinkPlan Plan, Guid MembershipId, LinkStep Step, DateTimeOffset At);

public static class IdentityLink
{
    public static readonly TimeSpan DecisionWindow = TimeSpan.FromMinutes(30);

    public static bool CanAppend(IdentityLinkPlan plan, IReadOnlyList<LinkEvent> history,
        LinkStep next, DateTimeOffset now)
    {
        if (!plan.Valid || history.Any(e => e.Plan != plan || e.MembershipId != history[0].MembershipId || e.At > now))
            return false;
        if (history.Count == 0) return next == LinkStep.Requested;
        if (history.Any(e => e.Step == LinkStep.Revoked)) return false;
        if (next == LinkStep.Revoked) return true;
        return now < history[0].At + DecisionWindow && (next, history) switch
        {
            (LinkStep.Confirmed, [{ Step: LinkStep.Requested }]) => true,
            (LinkStep.Approved, [{ Step: LinkStep.Requested }, { Step: LinkStep.Confirmed }]) => true,
            _ => false
        };
    }

    public static bool Active(IdentityLinkPlan plan, IReadOnlyList<LinkEvent> history, DateTimeOffset issued) =>
        history is [{ Step: LinkStep.Requested } request, { Step: LinkStep.Confirmed } confirmation,
                    { Step: LinkStep.Approved } approval]
        && plan.Valid && history.All(e => e.Plan == plan && e.MembershipId == request.MembershipId)
        && request.At <= confirmation.At && confirmation.At <= approval.At
        && approval.At < request.At + DecisionWindow && issued > approval.At;
}
