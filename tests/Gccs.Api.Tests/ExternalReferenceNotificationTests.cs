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
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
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

    [PolicyDatabaseFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Renewal_notifications_are_scoped_durable_and_rechecked()
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GCCS_TEST_POLICY_DATABASE"));
        Assert.Equal("evidence_policy_test", cs.Database);
        Assert.True(cs.Host is "127.0.0.1" or "localhost" || cs.Host!.StartsWith('/'));
        var clock = new Clock();
        var mail = new SyntheticSender();
        await using var factory = Factory(true, cs.ConnectionString, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IAssignmentEmailSender>(mail);
            services.AddSingleton(new AssignmentEmailDeliverySettings("https://example.invalid", TimeSpan.FromMinutes(1), 1));
            services.AddScoped<IEvidenceRenewalNotifications, EfEvidenceRenewalNotifications>();
            services.AddScoped<IEvidenceRenewalProcessor, EfEvidenceRenewalNotifications>();
            services.AddScoped<IAssignmentNotificationRepository, EfAssignmentNotificationRepository>();
            services.AddScoped<AssignmentNotificationService>();
        });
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
