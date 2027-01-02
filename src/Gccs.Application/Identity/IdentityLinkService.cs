using Gccs.Application.Common;
using Gccs.Domain.Identity;

namespace Gccs.Application.Identity;

public interface IIdentityLinkStore
{
    Task LockAsync(CancellationToken ct);
    Task<bool> TryLockEmailChangeAsync(CancellationToken ct);
    Task<IReadOnlyList<LinkEvent>> HistoryAsync(IdentityLinkPlan plan, CancellationToken ct);
    Task<Guid?> EligibleMembershipAsync(IdentityLinkPlan plan, string? email, CancellationToken ct,
        bool resolving = false);
    Task<bool> NoticeSentAsync(Guid caseId, LinkStep step, CancellationToken ct);
    Task AppendAsync(LinkEvent entry, Guid actorId, CancellationToken ct);
}

public sealed record LinkActor(Guid Directory, Guid Subject, string? Email, bool Operator,
    DateTimeOffset Issued, DateTimeOffset Expires, DateTimeOffset NotBefore, bool Mfa = false)
{
    public bool ValidAt(DateTimeOffset now) => Issued <= now && NotBefore <= now && now < Expires;
}

public sealed class IdentityLinkService(IIdentityLinkStore store, IApplicationTransaction transaction, TimeProvider clock)
{
    public async Task<bool> ResolveAsync(IdentityLinkPlan plan, LinkActor customer, CancellationToken ct)
    {
        if (customer.Subject != plan.CustomerId || customer.Directory != plan.CustomerDirectoryId ||
            string.IsNullOrWhiteSpace(customer.Email) || !customer.ValidAt(clock.GetUtcNow())) return false;
        var history = await store.HistoryAsync(plan, ct);
        return IdentityLink.Active(plan, history, customer.Issued)
            && await store.EligibleMembershipAsync(plan, customer.Email, ct, resolving: true) == history[0].MembershipId;
    }

    private static bool StrongOwner(IdentityLinkPlan plan, LinkActor actor, DateTimeOffset now) =>
        plan.SingleOperator is { } policy && policy.Open(now) && actor.Directory == plan.WorkforceDirectoryId
        && actor.Subject == plan.OwnerId && actor.Operator && actor.Mfa && actor.ValidAt(now)
        && actor.Issued >= policy.StartsAt && actor.Issued >= now.AddMinutes(-5);

    public async Task<string?> ChallengeAsync(IdentityLinkPlan plan, LinkActor actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!plan.Valid || !StrongOwner(plan, actor, now)) return null;
        var history = await store.HistoryAsync(plan, ct);
        if (!IdentityLink.CanAppend(plan, history, LinkStep.Approved, now) ||
            !await store.NoticeSentAsync(plan.CaseId, LinkStep.Confirmed, ct) ||
            await store.EligibleMembershipAsync(plan, null, ct) != history[0].MembershipId) return null;
        return plan.SingleOperator!.Challenge(history[1]);
    }

    public Task<bool> ChangeAsync(IdentityLinkPlan plan, LinkActor actor, LinkStep step, CancellationToken ct,
        string? signature = null)
    {
        var workforce = actor.Directory == plan.WorkforceDirectoryId;
        var owner = workforce && actor.Subject == plan.OwnerId;
        var reviewer = plan.SingleOperator is null && workforce && actor.Subject == plan.ReviewerId && actor.Operator;
        var permitted = step switch
        {
            LinkStep.Requested => owner && (plan.OriginalEmail is null ||
                string.Equals(actor.Email, plan.OriginalEmail, StringComparison.OrdinalIgnoreCase)),
            LinkStep.Confirmed => actor.Directory == plan.CustomerDirectoryId && actor.Subject == plan.CustomerId
                && !string.IsNullOrWhiteSpace(actor.Email),
            LinkStep.Approved when plan.SingleOperator != null => owner && actor.Operator && actor.Mfa,
            LinkStep.Approved => reviewer && (plan.ReplacementEmail is null ||
                plan.IsIndependentReviewerEmail(actor.Email)),
            LinkStep.Revoked => owner || reviewer,
            _ => false
        };
        if (!plan.Valid || !permitted) return Task.FromResult(false);

        return transaction.ExecuteAsync(async token =>
        {
            await store.LockAsync(token);
            var history = await store.HistoryAsync(plan, token);
            var now = clock.GetUtcNow();
            if (!actor.ValidAt(now) || actor.Issued < now - TimeSpan.FromMinutes(15)
                || !IdentityLink.CanAppend(plan, history, step, now)) return false;

            if (plan.SingleOperator is { } policy && step != LinkStep.Revoked)
            {
                if (step == LinkStep.Confirmed)
                {
                    if (actor.Issued < policy.StartsAt || actor.Issued <= history[0].At) return false;
                }
                else if (!StrongOwner(plan, actor, now)) return false;

                if (step == LinkStep.Approved && (!policy.Verify(history[1], signature) ||
                    !await store.NoticeSentAsync(plan.CaseId, LinkStep.Confirmed, token))) return false;
            }

            if (step == LinkStep.Approved && (plan.ReplacementEmail != null || plan.SingleOperator != null) &&
                !await store.TryLockEmailChangeAsync(token)) return false;

            // Revocation must still work after a suspension, reassignment or email change.
            var membership = step == LinkStep.Revoked ? history[0].MembershipId :
                await store.EligibleMembershipAsync(plan, step == LinkStep.Confirmed ? actor.Email : null, token);
            if (membership is null || history.Any(e => e.MembershipId != membership)) return false;
            var nonce = plan.SingleOperator != null && step == LinkStep.Confirmed
                ? Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) : null;
            await store.AppendAsync(new(plan, membership.Value, step, now, plan.EmailBinding,
                plan.SingleOperator?.Binding, nonce), actor.Subject, token);
            return true;
        }, ct);
    }
}
