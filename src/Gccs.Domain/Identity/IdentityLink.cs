using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace Gccs.Domain.Identity;

// Directories are Entra tenants. TenantId is the contractor workspace.
public sealed record IdentityLinkPlan(Guid CaseId, Guid TenantId, Guid WorkforceDirectoryId,
    Guid OwnerId, Guid CustomerDirectoryId, Guid CustomerId, Guid ReviewerId)
{
    // Only server-side case configuration can opt into a change of address.
    public string? OriginalEmail { get; init; }
    public string? ReplacementEmail { get; init; }
    public override string ToString() => $"IdentityLinkPlan {CaseId}";

    public string? EmailBinding => ReplacementEmail is null ? null :
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"owner-email-v1|{CaseId:D}|{OriginalEmail}|{ReplacementEmail}")));

    public SingleOperatorPolicy? SingleOperator { get; init; }

    internal static bool Canonical(string? email) =>
        email is { Length: > 0 and <= 320 } && email.All(c => c is > ' ' and < (char)127 && c != '|')
        && email == email.ToLowerInvariant() && MailAddress.TryCreate(email, out var parsed)
        && parsed.Address == email && parsed.Host.Contains('.') && !parsed.Host.EndsWith('.');

    public bool IsIndependentReviewerEmail(string? email) =>
        email is { Length: > 0 and <= 320 } && email.All(char.IsAscii)
        && Canonical(email.ToLowerInvariant())
        && !string.Equals(email, OriginalEmail, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(email, ReplacementEmail, StringComparison.OrdinalIgnoreCase);

    public bool Valid =>
        ((OriginalEmail is null && ReplacementEmail is null) ||
            (Canonical(OriginalEmail) && Canonical(ReplacementEmail) && OriginalEmail != ReplacementEmail))
        && !new[] { CaseId, TenantId, WorkforceDirectoryId, OwnerId, CustomerDirectoryId, CustomerId, ReviewerId }.Contains(Guid.Empty)
        && WorkforceDirectoryId != CustomerDirectoryId && OwnerId != CustomerId
        && (SingleOperator is null ? ReviewerId != OwnerId && ReviewerId != CustomerId :
            ReviewerId == OwnerId && OriginalEmail is null && ReplacementEmail is null && SingleOperator.Valid);
}

public enum LinkStep { Requested = 1, Confirmed, Approved, Revoked }

public sealed record LinkEvent(IdentityLinkPlan Plan, Guid MembershipId, LinkStep Step, DateTimeOffset At,
    string? EmailBinding = null, string? PolicyBinding = null, string? Nonce = null);

public static class IdentityLink
{
    public static readonly TimeSpan DecisionWindow = TimeSpan.FromMinutes(30);

    public static bool CanAppend(IdentityLinkPlan plan, IReadOnlyList<LinkEvent> history,
        LinkStep next, DateTimeOffset now)
    {
        if (!plan.Valid || history.Any(e => e.Plan != plan || e.EmailBinding != plan.EmailBinding || e.PolicyBinding != plan.SingleOperator?.Binding ||
            e.MembershipId != history[0].MembershipId || e.At > now))
            return false;
        if (next != LinkStep.Revoked && plan.SingleOperator is { } policy && !policy.Open(now)) return false;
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
        && plan.Valid && history.All(e => e.Plan == plan && e.EmailBinding == plan.EmailBinding &&
            e.PolicyBinding == plan.SingleOperator?.Binding && e.MembershipId == request.MembershipId)
        && (plan.SingleOperator is null || (plan.SingleOperator.Open(request.At) && plan.SingleOperator.Open(approval.At)
            && confirmation.Nonce is { Length: 64 }))
        && request.At <= confirmation.At && confirmation.At <= approval.At
        && approval.At < request.At + DecisionWindow && issued > approval.At;
}
