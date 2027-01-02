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
    Task AppendAsync(LinkEvent entry, Guid actorId, CancellationToken ct);
}

public sealed record LinkActor(Guid Directory, Guid Subject, string? Email, bool Operator,
    DateTimeOffset Issued, DateTimeOffset Expires, DateTimeOffset NotBefore)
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

    public Task<bool> ChangeAsync(IdentityLinkPlan plan, LinkActor actor, LinkStep step, CancellationToken ct)
    {
        var workforce = actor.Directory == plan.WorkforceDirectoryId;
        var owner = workforce && actor.Subject == plan.OwnerId;
        var reviewer = workforce && actor.Subject == plan.ReviewerId && actor.Operator;
        var permitted = step switch
        {
            LinkStep.Requested => owner && (plan.OriginalEmail is null ||
                string.Equals(actor.Email, plan.OriginalEmail, StringComparison.OrdinalIgnoreCase)),
            LinkStep.Confirmed => actor.Directory == plan.CustomerDirectoryId && actor.Subject == plan.CustomerId
                && !string.IsNullOrWhiteSpace(actor.Email),
            LinkStep.Approved => reviewer && (plan.ReplacementEmail is null ||
                (!string.IsNullOrWhiteSpace(actor.Email) &&
                 !string.Equals(actor.Email, plan.OriginalEmail, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(actor.Email, plan.ReplacementEmail, StringComparison.OrdinalIgnoreCase))),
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

            if (step == LinkStep.Approved && plan.ReplacementEmail != null &&
                !await store.TryLockEmailChangeAsync(token)) return false;

            // Revocation must still work after a suspension, reassignment or email change.
            var membership = step == LinkStep.Revoked ? history[0].MembershipId :
                await store.EligibleMembershipAsync(plan, step == LinkStep.Confirmed ? actor.Email : null, token);
            if (membership is null || history.Any(e => e.MembershipId != membership)) return false;
            await store.AppendAsync(new(plan, membership.Value, step, now, plan.EmailBinding), actor.Subject, token);
            return true;
        }, ct);
    }
}
