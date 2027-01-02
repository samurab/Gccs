using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using Gccs.Domain.Identity;
using Gccs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gccs.Infrastructure.Identity;

public interface IRecoveryNoticeSender
{
    Task SendAsync(string recipient, LinkStep step, CancellationToken ct);
}

public sealed class RecoveryNoticeSender(IOptions<InvitationEmailOptions> configuration) : IRecoveryNoticeSender
{
    public async Task SendAsync(string recipient, LinkStep step, CancellationToken ct)
    {
        var options = configuration.Value;
        if (!options.Enabled || !options.UseManagedIdentity || options.Provider != "AzureCommunicationServices")
            throw new InvalidOperationException("Recovery notifications require managed email delivery.");
        var client = new EmailClient(new Uri(options.Endpoint), new DefaultAzureCredential());
        var result = await client.SendAsync(WaitUntil.Completed, options.SenderAddress, recipient,
            "FeDril Owner recovery security notice",
            null, $"A single-operator Owner recovery decision was recorded. Status {step}. " +
                "If you did not initiate this, contact your security administrator immediately to revoke the case.",
            cancellationToken: ct);
        if (!result.HasValue || result.Value.Status != EmailSendStatus.Succeeded)
            throw new InvalidOperationException("Recovery notification was not accepted.");
    }
}

// The immutable event is the outbox. A crash after provider acceptance may repeat a notice.
public sealed class RecoveryNoticeDelivery(GccsDbContext db, IRecoveryNoticeSender sender)
{
    public async Task DeliverAsync(IdentityLinkPlan plan, CancellationToken ct)
    {
        if (!plan.Valid || plan.SingleOperator is not { } policy) return;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(183665112, 3) AS \"Value\"")
            .SingleAsync(ct)) return;

        var next = await db.Database.SqlQuery<int>($"""
            SELECT e.step AS "Value" FROM gccs.single_owner_events e
            WHERE e.case_id={plan.CaseId} AND e.single_operator_binding={policy.Binding}
                AND e.tenant_id={plan.TenantId} AND e.owner_id={plan.OwnerId} AND e.customer_id={plan.CustomerId}
                AND e.workforce_directory_id={plan.WorkforceDirectoryId} AND e.customer_directory_id={plan.CustomerDirectoryId}
                AND NOT EXISTS (SELECT FROM gccs.identity_link_notice_receipts r
                    WHERE r.case_id=e.case_id AND r.step=e.step)
            ORDER BY e.step LIMIT 1
            """).SingleOrDefaultAsync(ct);
        if (next == 0) return;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        await sender.SendAsync(policy.AlertEmail, (LinkStep)next, deadline.Token);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO gccs.identity_link_notice_receipts(case_id,step) VALUES ({plan.CaseId},{next})
            """, ct);
        await tx.CommitAsync(ct);
    }
}
