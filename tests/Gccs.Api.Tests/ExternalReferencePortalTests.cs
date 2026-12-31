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
    [PolicyDatabaseFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Portal_decisions_are_bound_to_the_scope_request_and_independent_membership()
    {
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GCCS_TEST_POLICY_DATABASE"));
        Assert.Equal("evidence_policy_test", cs.Database);
        Assert.True(cs.Host is "127.0.0.1" or "localhost" || cs.Host!.StartsWith('/'));
        var clock = new Clock();
        var mail = new SyntheticSender();
        await using var factory = Factory(true, cs.ConnectionString, services =>
        {
            services.AddSingleton<PortalConfigurationEnabled>();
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
        async Task Race(Guid actor, string route, object body)
        {
            var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
            {
                using var request = Request(actor, AdminPath + route, body);
                using var response = await client.SendAsync(request);
                return (int)response.StatusCode;
            }));
            Assert.Equal([204, 409], outcomes.Order().ToArray());
        }
        async Task<AdministrationView> Read(Guid actor, Guid? target = null) =>
            (await Send(client, actor, AdminPath, null, 200, target)).Deserialize<AdministrationView>(JsonSerializerOptions.Web)!;

        var payload = JsonSerializer.Serialize(new
        {
            tenantId = tenant, contractClauseId = clause, obligationId = obligation, enabled = false,
            mode = "PortalSetup", revision = 1, expiresAt = DateTime.UtcNow.AddDays(3), approvalId = "initial",
            noticeVersion = Gccs.Application.NoCui.NoCuiNotice.CurrentVersion, manualTransferApproved = true,
            approvedHost = "synthetic.sharepoint.us"
        });
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO gccs.external_reference_policies(tenant_id,payload) VALUES ({tenant},{payload})");
        await SeedPolicy(db, other, otherClause, false);
        var initial = await Read(custodian);
        var binding = initial.Binding;
        Assert.Equal("Unconfigured", initial.Status);
        Assert.Null(initial.Portal!.CurrentUrl);
        Assert.False(initial.CanRequest);
        await Send(client, custodian, Collection, null, 404);
        var manual = await Read(custodian, other);
        Assert.Null(manual.Portal);
        const string request = AdminPath + "/portal-request";
        const string approve = AdminPath + "/portal-approve";
        var create = new { binding, url = Portal };
        await Send(client, custodian, request, new { manual.Binding, url = Portal }, 409, other);
        foreach (var route in new[] { "portal-request", "portal-approve", "portal-withdraw", "portal-reject" })
            await Send(client, replacement, AdminPath + "/" + route, create, 403);
        foreach (var bad in new[] { Portal + "?x", Portal + "#fragment", Portal + "\n", Portal.Replace("https:", "http:"),
            Portal.Replace("synthetic", "another"), Portal.Replace("Review", "Review%2F"), Portal.Replace("Index", "../Index"),
            Portal.Replace("synthetic", "name@synthetic"), Portal.Replace(".us/", ".us:443/"), Portal.Replace(".aspx", ".pdf") })
            await Send(client, custodian, request, new { binding, url = bad }, 409);
        Assert.Empty((await Read(custodian)).History);
        Assert.Empty(await Inbox(reviewer, tenant));
        await Race(custodian, "/portal-request", create);
        var proposal = (await Read(reviewer)).Portal!.Pending!;
        Assert.Equal(Portal, proposal.Url);
        Assert.True(proposal.CanApprove && proposal.CanReject && !proposal.CanWithdraw);
        Assert.False((await Read(custodian)).Portal!.Pending!.CanApprove);
        var decision = new { binding, requestId = proposal.Id };
        foreach (var route in new[] { "portal-withdraw", "portal-reject", "portal-approve" })
        {
            await Send(client, reviewer, AdminPath + "/" + route, new { binding, requestId = Guid.NewGuid() }, 409);
            await Send(client, reviewer, AdminPath + "/" + route, decision, 409, other);
        }
        await Send(client, custodian, approve, decision, 409);
        await Send(client, reviewer, approve, new { binding, decision.requestId, url = Portal }, 400);
        await Send(client, reviewer, AdminPath + "/portal-withdraw", decision, 409);
        await Send(client, custodian, AdminPath + "/portal-reject", decision, 409);
        await Send(client, custodian, AdminPath + "/request", new { binding }, 409);
        await Send(client, custodian, AdminPath + "/approve", decision, 409);
        Assert.Equal("portal_approval", Assert.Single(await Inbox(reviewer, tenant)).Category);
        Assert.Empty(await Inbox(reviewer, other));
        await Tick(tenant);
        Assert.Equal(RenewalNoticeKind.PortalApproval, Assert.Single(mail.Mail).Renewal!.Kind);
        Assert.DoesNotContain("sharepoint", JsonSerializer.Serialize(mail.Mail));
        clock.Offset = TimeSpan.FromHours(25);
        await Send(client, reviewer, approve, decision, 409);
        clock.Offset = TimeSpan.Zero;
        await Update(factory, d => d.TenantMemberships.Single(m => m.Id == custodianId).RoleName = RoleCatalog.Contributor);
        await Send(client, reviewer, approve, decision, 409);
        await Update(factory, d => d.TenantMemberships.Single(m => m.Id == custodianId).RoleName = RoleCatalog.Owner);
        fault.Enabled = true;
        await Send(client, reviewer, approve, decision, 500);
        fault.Enabled = false;
        Assert.Single((await Read(custodian)).History);
        Assert.Empty(await Inbox(custodian, tenant));
        await Race(reviewer, "/portal-approve", decision);
        var current = await Read(custodian);
        Assert.Equal(2, current.Revision);
        Assert.Equal(initial.ExpiresAt, current.ExpiresAt);
        Assert.Equal(Portal, current.Portal!.CurrentUrl);
        Assert.Equal("PortalApproved", current.History.First().Action);
        Assert.Single(await Inbox(custodian, tenant));
        await Send(client, custodian, request, create, 409);
        await Send(client, custodian, request, new { current.Binding, url = Portal }, 409);
        await Send(client, custodian, Collection, Create with { PolicyBinding = current.Binding! }, 204);
        var reference = Assert.Single((await List(client, custodian)).Items);
        await Send(client, custodian, Route(reference.Id, "confirm-mapping"), new { revision = 1, policyBinding = current.Binding }, 204);
        var next = Portal.Replace("Index", "Updated");
        var change = new { current.Binding, url = next };
        foreach (var operation in new[] { "withdraw", "reject", "approve" })
        {
            await Send(client, custodian, request, change, 204);
            var pending = await Read(reviewer);
            Assert.Equal(Portal, pending.Portal!.CurrentUrl);
            Assert.False(pending.CanRequest);
            // The renewal writer also serves instances with portal configuration switched off.
            // Both writers must enforce exclusion independently of the browser and feature flags.
            var accepted = await db.Database.SqlQuery<bool>($"""
                SELECT gccs.apply_evidence_policy_action({tenant},{custodian},
                    (SELECT max(sequence) FROM gccs.external_reference_policies WHERE tenant_id={tenant}),
                    'Requested',NULL) AS "Value"
                """).SingleAsync();
            Assert.False(accepted);
            Assert.False(await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT FROM gccs.evidence_policy_actions WHERE tenant_id={tenant}) AS "Value"
                """).SingleAsync());
            await Send(client, operation == "withdraw" ? custodian : reviewer, AdminPath + "/portal-" + operation,
                new { current.Binding, requestId = pending.Portal.Pending!.Id }, 204);
        }
        var final = await Read(custodian);
        Assert.Equal(next, final.Portal!.CurrentUrl);
        Assert.Equal(3, final.Revision);
        Assert.Equal(1, final.ReconfirmationCount);
        Assert.Equal("ReconfirmationRequired", Assert.Single((await List(client, custodian)).Items).State);
        var handoff = Route(reference.Id, "prepare-portal");
        await Send(client, custodian, handoff, new { revision = 2, policyBinding = current.Binding }, 409);
        var destination = await Send(client, custodian, handoff, new { revision = 2, policyBinding = final.Binding }, 200);
        Assert.Equal(next, destination.GetProperty("url").GetString());
        Assert.Equal(manual.Binding, (await Read(custodian, other)).Binding);
        Assert.DoesNotContain(logs.Entries, e => e.Contains("synthetic.sharepoint.us"));
        var audit = await db.AuditLogEntries.Where(e => e.TenantId == tenant).ToListAsync();
        Assert.DoesNotContain(audit, e => e.Summary.Contains("sharepoint") || e.MetadataJson.Contains("sharepoint"));
        Assert.Equal(8, audit.Count(e => e.EntityType == "EvidencePolicy"));
        Assert.Equal(8, final.History.Length);

        // The database guard must independently reject rewriting a historical decision.
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE gccs.portal_decisions SET actor_id={reviewer} WHERE tenant_id={tenant}"));
        Assert.Equal("P0001", error.SqlState);
        await Send(client, reviewer, AdminPath + "/request", new { final.Binding }, 204);
        await Send(client, custodian, request, new { final.Binding, url = Portal }, 409);
        Assert.False((await Read(custodian)).Portal!.CanRequest);
    }
}
