using System.Net.Http.Json;
using System.Text.Json;
using Gccs.Application.Evidence;
using Gccs.Application.Notifications;
using Gccs.Domain.Identity;
using Gccs.Infrastructure.Notifications;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Gccs.Api.Tests;

public sealed partial class ExternalReferenceEndpointTests
{
    private sealed class Clock : TimeProvider
    {
        public TimeSpan Offset;
        public DateTimeOffset? FixedNow { get; set; }
        public override DateTimeOffset GetUtcNow() => FixedNow ?? DateTimeOffset.UtcNow + Offset;
    }

    private sealed class SyntheticSender : IAssignmentEmailSender
    {
        public bool IsConfigured => true;
        public bool Fail;
        public readonly List<AssignmentEmailMessage> Mail = [];
        public Task<AssignmentEmailSendResult> SendAsync(AssignmentEmailMessage message, CancellationToken ct)
        {
            lock (Mail) Mail.Add(message);
            if (Fail) throw new TimeoutException();
            return Task.FromResult(new AssignmentEmailSendResult("synthetic"));
        }
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> NotificationFactory(Clock clock, SyntheticSender mail)
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GCCS_TEST_POLICY_DATABASE"));
        Assert.Equal("evidence_policy_test", cs.Database);
        Assert.True(cs.Host is "127.0.0.1" or "localhost" || cs.Host!.StartsWith('/'));
        return Factory(true, cs.ConnectionString, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IAssignmentEmailSender>(mail);
            services.AddSingleton(new AssignmentEmailDeliverySettings("https://example.invalid", TimeSpan.FromMinutes(1), 1));
            services.AddScoped<IEvidenceRenewalNotifications, EfEvidenceRenewalNotifications>();
            services.AddScoped<IEvidenceRenewalProcessor, EfEvidenceRenewalNotifications>();
            services.AddScoped<IAssignmentNotificationRepository, EfAssignmentNotificationRepository>();
            services.AddScoped<AssignmentNotificationService>();
        });
    }

    [PolicyDatabaseFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Expiring_notices_survive_Postgres_precision_without_changing_policy_expiry()
    {
        var expiry = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(2).AddTicks(1234567));
        var clock = new Clock { FixedNow = expiry.AddDays(-1) };
        var mail = new SyntheticSender();
        await using var factory = NotificationFactory(clock, mail);
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        await Update(factory, d => d.TenantMemberships.Single(m => m.Id == replacementId).RoleName = RoleCatalog.Contributor);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO gccs.external_reference_policies(payload) VALUES ('Enabled')");
        await SeedPolicy(db, tenant, clause, false, expiry.UtcDateTime);
        await SeedPolicy(db, other, otherClause, true, expiry.UtcDateTime);

        async Task Tick(Guid id)
        {
            using var job = factory.Services.CreateScope();
            await job.ServiceProvider.GetRequiredService<IEvidenceRenewalProcessor>().ProcessAsync(id, default);
        }
        async Task<NotificationCenterItemDto[]> Inbox(Guid id) =>
            (await Send(client, reviewer, "/api/notifications", null, 200, id))
                .Deserialize<NotificationCenterItemDto[]>(JsonSerializerOptions.Web)!;

        foreach (var id in new[] { tenant, other })
        {
            await Tick(id);
            await Tick(id);
        }
        Assert.Equal(4, mail.Mail.Count);
        Assert.All(mail.Mail, m => Assert.Equal(RenewalNoticeKind.Expiring, m.Renewal!.Kind));
        foreach (var id in new[] { tenant, other })
        {
            var rows = await db.Set<EvidenceNotice>().AsNoTracking().Where(n => n.TenantId == id).ToArrayAsync();
            Assert.Equal(2, rows.Length);
            Assert.All(rows, n => Assert.Equal("Sent", n.EmailState));
            var view = (await Send(client, reviewer, AdminPath, null, 200, id))
                .Deserialize<AdministrationView>(JsonSerializerOptions.Web)!;
            Assert.Equal(expiry, view.ExpiresAt);
            clock.FixedNow = expiry.AddTicks(-1);
            Assert.Single(await Inbox(id));
            clock.FixedNow = expiry;
            Assert.Empty(await Inbox(id));
        }
    }

    [PolicyDatabaseFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Concurrent_evidence_reads_commit_one_acknowledgement_and_audit()
    {
        await using var factory = NotificationFactory(new Clock(), new SyntheticSender());
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        await db.Database.ExecuteSqlRawAsync("INSERT INTO gccs.external_reference_policies(payload) VALUES ('Enabled')");
        await SeedPolicy(db, tenant, clause, true);
        var id = Guid.NewGuid();
        db.Set<EvidenceNotice>().Add(new EvidenceNotice
        {
            Id = id, TenantId = tenant, MembershipId = reviewerId,
            PolicySequence = await db.Database.SqlQuery<long>(
                $"SELECT sequence AS \"Value\" FROM gccs.external_reference_policies WHERE tenant_id={tenant}").SingleAsync(),
            EventId = Guid.NewGuid(), Kind = nameof(RenewalNoticeKind.PortalWithdrawn),
            CreatedAt = DateTimeOffset.UtcNow, EmailState = "Suppressed"
        });
        await db.SaveChangesAsync();
        var notices = db.Set<EvidenceNotice>().AsNoTracking().Where(n => n.Id == id);
        var events = db.AuditLogEntries.AsNoTracking().Where(a => a.TenantId == tenant && a.EntityId == id.ToString());
        var path = $"/api/notifications/{id}/read";
        await Send(client, reviewer, path, new {}, 404, other);
        await Send(client, custodian, path, new {}, 404);
        using (var failure = factory.Services.CreateScope())
        {
            var context = failure.ServiceProvider.GetRequiredService<GccsDbContext>();
            context.SavingChanges += (_, _) => throw new InvalidOperationException("Synthetic audit failure");
            var service = failure.ServiceProvider.GetRequiredService<IEvidenceRenewalNotifications>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.InboxAsync(tenant, reviewer, id, default));
        }
        Assert.Null((await notices.SingleAsync()).ReadAt);
        Assert.False(await events.AnyAsync());

        async Task<DateTimeOffset?> Mark() => (await Send(client, reviewer, path, new {}, 200))
            .Deserialize<NotificationCenterItemDto>(JsonSerializerOptions.Web)!.ReadAt;

        // Hold the target row until both HTTP requests are waiting to write.
        await using var gate = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT id FROM gccs.evidence_notices WHERE id={id} FOR UPDATE");
        var race = Task.WhenAll(Mark(), Mark());
        var waiting = 0;
        for (var attempt = 0; attempt < 200 && waiting < 2; attempt++)
        {
            await Task.Delay(25);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_stat_clear_snapshot()");
            waiting = await db.Database.SqlQueryRaw<int>("""
                SELECT count(*)::int AS "Value" FROM pg_stat_activity
                WHERE datname=current_database() AND wait_event_type='Lock' AND query LIKE '%evidence_notices%'
                """).SingleAsync();
        }
        await gate.CommitAsync();
        var results = await race;
        Assert.True(waiting >= 2);
        var readAt = (await notices.SingleAsync()).ReadAt;
        Assert.NotNull(readAt);
        Assert.Equal(readAt, await Mark());
        var audit = await events.SingleAsync();
        Assert.Equal(reviewer, audit.ActorUserId);
        Assert.Equal("Evidence notification PortalWithdrawn · Read", audit.Summary);
        Assert.All(results, result => Assert.Equal(readAt, result));
    }

    [PolicyDatabaseFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Renewal_notifications_are_scoped_durable_and_rechecked()
    {
        var clock = new Clock();
        var mail = new SyntheticSender();
        await using var factory = NotificationFactory(clock, mail);
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        await Update(factory, d => d.TenantMemberships.Single(m => m.Id == replacementId).RoleName = RoleCatalog.Contributor);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO gccs.external_reference_policies(payload) VALUES ('Enabled')");
        await SeedPolicy(db, tenant, clause, false);
        await SeedPolicy(db, other, otherClause, true);
        async Task Tick(Guid id, double hours = 0)
        {
            clock.Offset = TimeSpan.FromHours(hours);
            using var job = factory.Services.CreateScope();
            await job.ServiceProvider.GetRequiredService<IEvidenceRenewalProcessor>().ProcessAsync(id, default);
            clock.Offset = TimeSpan.Zero;
        }
        async Task<NotificationCenterItemDto[]> Inbox(Guid user, Guid id)
        {
            using var res = await client.SendAsync(Request(user, "/api/notifications", null, id));
            res.EnsureSuccessStatusCode();
            return (await res.Content.ReadFromJsonAsync<NotificationCenterItemDto[]>())!;
        }
        async Task Mark(Guid user, Guid id, Guid notice, int status)
        {
            using var res = await client.SendAsync(Request(user, $"/api/notifications/{notice}/read", new {}, id));
            Assert.Equal(status, (int)res.StatusCode);
        }
        async Task<AdministrationView> Read(Guid id) =>
            (await Send(client, custodian, AdminPath, null, 200, id)).Deserialize<AdministrationView>(JsonSerializerOptions.Web)!;
        var alpha = await Read(tenant);
        var beta = await Read(other);
        var command = new { binding = alpha.Binding };
        fault.Enabled = true;
        await Send(client, custodian, AdminPath + "/request", command, 500);
        fault.Enabled = false;
        Assert.False(await db.Set<EvidenceNotice>().AnyAsync(n => n.TenantId == tenant));
        await Task.WhenAll(Tick(tenant), Tick(tenant));
        Assert.Equal(2, mail.Mail.Count);
        Assert.All(mail.Mail, m => Assert.Equal(RenewalNoticeKind.Expiring, m.Renewal!.Kind));
        await Send(client, custodian, AdminPath + "/request", command, 204);
        var pending = (await Read(tenant)).Pending!;
        var notice = Assert.Single(await Inbox(reviewer, tenant));
        Assert.Equal("evidence_approval", notice.Category);
        Assert.Empty(await Inbox(custodian, tenant));
        Assert.Empty(await Inbox(reviewer, other));
        await Mark(reviewer, other, notice.Id, 404);
        await Mark(custodian, tenant, notice.Id, 404);
        await Mark(reviewer, tenant, notice.Id, 200);
        Assert.NotNull(Assert.Single(await Inbox(reviewer, tenant)).ReadAt);
        await Tick(tenant);
        await Tick(tenant);
        await Tick(tenant, 12.1);
        await Tick(tenant, 12.2);
        await Tick(tenant, 22.1);
        Assert.Equal([RenewalNoticeKind.ApprovalRequired, RenewalNoticeKind.Reminder12h, RenewalNoticeKind.Reminder2h],
            mail.Mail.Skip(2).Select(x => x.Renewal!.Kind).ToArray());
        Assert.All(mail.Mail.Skip(2), m => Assert.Equal($"{reviewer:N}@example.invalid", m.RecipientEmail));
        await Send(client, custodian, AdminPath + "/withdraw", new { binding = alpha.Binding, requestId = pending.Id }, 204);
        await Tick(tenant);
        Assert.Contains(mail.Mail, m => m.Renewal!.Kind == RenewalNoticeKind.Withdrawn);
        Assert.DoesNotContain(await Inbox(reviewer, tenant), x => x.Category == "evidence_approval");
        await Send(client, custodian, AdminPath + "/request", command, 204);
        var next = (await Read(tenant)).Pending!;
        var sent = mail.Mail.Count;
        await Send(client, reviewer, AdminPath + "/approve", new { binding = alpha.Binding, requestId = next.Id }, 204);
        await Tick(tenant);
        Assert.Equal(RenewalNoticeKind.Approved, Assert.Single(mail.Mail.Skip(sent)).Renewal!.Kind);
        Assert.Equal($"{custodian:N}@example.invalid", mail.Mail.Last().RecipientEmail);
        await Send(client, custodian, AdminPath + "/request", new { binding = beta.Binding }, 204, other);
        Assert.Single(await Inbox(reviewer, other));
        await Tick(other);
        Assert.Equal(RenewalNoticeKind.ApprovalRequired, mail.Mail.Last().Renewal!.Kind);
        await Update(factory, d => d.NotificationPreferences.Add(new NotificationPreferenceEntity
        {
            Id = Guid.NewGuid(), TenantId = other, UserId = reviewer, RoleName = RoleCatalog.Owner,
            EvidenceRequestNotificationsEnabled = false, CreatedAt = DateTimeOffset.UtcNow
        }));
        var beforeOptOut = mail.Mail.Count;
        await Tick(other, 12.1);
        Assert.Equal(beforeOptOut, mail.Mail.Count);
        clock.Offset = TimeSpan.FromHours(12.1);
        Assert.Contains("reminder", Assert.Single(await Inbox(reviewer, other)).Placeholder);
        clock.Offset = TimeSpan.Zero;
        await Update(factory, d => d.NotificationPreferences.Single(x => x.TenantId == other &&
            x.UserId == reviewer).EvidenceRequestNotificationsEnabled = true);
        await Update(factory, d => d.TenantMemberships.Single(m => m.Id == otherReviewer).RoleName = RoleCatalog.Contributor);
        var count = mail.Mail.Count;
        await Tick(other, 22.1);
        Assert.Equal(count, mail.Mail.Count);
        Assert.Empty(await Inbox(reviewer, other));
        await Tick(other, 25);
        Assert.Equal(RenewalNoticeKind.TimedOut, Assert.Single(mail.Mail.Skip(count)).Renewal!.Kind);
        mail.Fail = true;
        await Send(client, reviewer, AdminPath + "/suspend", new { binding = (await Read(tenant)).Binding }, 204);
        await Tick(tenant);
        await Tick(tenant);
        Assert.Equal(2, mail.Mail.Count(m => m.Renewal!.Kind == RenewalNoticeKind.Suspended));
        Assert.Equal(2, await db.Set<EvidenceNotice>().CountAsync(n => n.TenantId == tenant && n.EmailState == "Unconfirmed"));
        Assert.All(mail.Mail, m =>
        {
            var content = AzureCommunicationAssignmentEmailSender.CreateContent(m);
            Assert.Contains("https://example.invalid/app#/settings", content.PlainText);
            Assert.DoesNotContain("sharepoint", content.Html);
            Assert.DoesNotContain(pending.Id.ToString(), content.PlainText);
            Assert.DoesNotContain(alpha.Binding!, content.Html);
        });
    }
}
