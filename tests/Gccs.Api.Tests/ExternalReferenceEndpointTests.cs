using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gccs.Application.Ai;
using Gccs.Application.Audit;
using Gccs.Application.Evidence;
using Gccs.Application.Identity;
using Gccs.Application.NoCui;
using Gccs.Application.Security;
using Gccs.Application.Tenancy;
using Gccs.Domain.Audit;
using Gccs.Domain.Common;
using Gccs.Domain.Companies;
using Gccs.Domain.Contracts;
using Gccs.Domain.Evidence;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure.Ai;
using Gccs.Infrastructure.Audit;
using Gccs.Infrastructure.Evidence;
using Gccs.Infrastructure.Identity;
using Gccs.Infrastructure.NoCui;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Gccs.Infrastructure.Reports;
using Gccs.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Gccs.Api.Tests;

public sealed partial class ExternalReferenceEndpointTests(WebApplicationFactory<Program> app) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Portal = "https://synthetic.sharepoint.us/sites/Review/SitePages/Index.aspx";
    private static readonly string Binding = new('A', 64);
    private static readonly string Replacement = new('B', 64);
    private static readonly string[] Actions = ["reveal-code", "prepare-portal", "confirm-mapping", "review", "retire"];
    private readonly Guid tenant = Guid.NewGuid(), other = Guid.NewGuid(), clause = Guid.NewGuid(), second = Guid.NewGuid();
    private readonly Guid custodian = Guid.NewGuid(), reviewer = Guid.NewGuid(), replacement = Guid.NewGuid();
    private readonly Guid custodianId = Guid.NewGuid(), reviewerId = Guid.NewGuid(), replacementId = Guid.NewGuid();
    private readonly Guid otherClause = Guid.NewGuid(), otherCustodian = Guid.NewGuid(), otherReviewer = Guid.NewGuid();
    private readonly string obligation = "synthetic-" + Guid.NewGuid().ToString("N");
    private readonly TestPolicy policy = new();
    private readonly AuditFault fault = new();
    private readonly LogCapture logs = new();

    private string Collection => $"/api/contract-obligations/{clause}/{obligation}/external-references";
    private static string Route(Guid id, string action) => $"/api/external-references/{id}/{action}";
    private CreateExternalReference Create => new(Binding, Guid.NewGuid(), custodianId, reviewerId);
    private static object Command(int revision = 1) => new { revision, policyBinding = Binding };

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Approved_requirements_follow_current_independent_acceptances_in_both_methods()
    {
        await using var factory = Factory(postgres: true);
        foreach (var portal in new[] { false, true })
        {
            policy.PortalEnabled = portal;
            policy.Requirements = [new("Inspection", 2), new("Training", 1), new("Assessment", 1)];
            using var client = factory.CreateClient();
            var path = portal ? Collection : Collection.Replace(clause.ToString(), second.ToString());
            async Task<ExternalReferenceList> Read() =>
                (await Send(client, reviewer, path, null, 200)).Deserialize<ExternalReferenceList>(JsonSerializerOptions.Web)!;

            Assert.All((await Read()).Coverage, rule => Assert.False(rule.Covered));
            foreach (var codes in new string[]?[] { null, [], ["Inspection", "Inspection"], ["untrusted"], ["ManagementApproval"], [null!] })
                await Send(client, custodian, path, Create with { RequirementCodes = codes }, 400);
            Assert.Empty((await Read()).Items);

            var due = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(6);
            var review = new ExternalReferenceCommand(2, Binding, "Reviewed", due, ["Inspection"]);
            for (var i = 1; i <= 2; i++)
            {
                var create = Create with { RequirementCodes = ["Inspection", "Training"] };
                await Send(client, custodian, path, create, 204);
                await Send(client, custodian, path, create, 409);
                var reference = (await Read()).Items.Single(x => x.State == "PendingMapping");
                var mapping = Route(reference.Id, "confirm-mapping");
                await Send(client, custodian, mapping, new { revision = 1, policyBinding = Binding,
                    requirementCodes = new[] { "Assessment" } }, 400);
                await Send(client, custodian, mapping, Command(), 204);
                var route = Route(reference.Id, "review");
                await Send(client, custodian, route, review, 403);
                await Send(client, reviewer, route, review, 404, other);
                await Send(client, reviewer, route, review with { AcceptedRequirementCodes = null }, 400);
                await Send(client, reviewer, route, review with { AcceptedRequirementCodes = ["Assessment"] }, 400);
                await Send(client, reviewer, route, review with { AcceptedRequirementCodes = ["Training", "Training"] }, 400);
                await Send(client, reviewer, route, review with { Outcome = "NeedsAttention", ReviewDueAt = null }, 400);
                fault.Enabled = true;
                await Send(client, reviewer, route, review, 500);
                fault.Enabled = false;
                Assert.Equal(i - 1, (await Read()).Coverage[0].CurrentReviews);
                await Send(client, reviewer, route, review, 204);
                await Send(client, reviewer, route, review, 409);
                var current = await Read();
                Assert.Equal(i, current.Coverage[0].CurrentReviews);
                Assert.Equal(i == 2, current.Coverage[0].Covered);
                Assert.False(current.Coverage[1].Covered);
                Assert.False(current.Coverage[2].Covered);
            }

            var first = (await Read()).Items[0];
            await Send(client, custodian, Route(first.Id, "retire"), Command(3), 204);
            var after = await Read();
            Assert.Equal(1, after.Coverage[0].CurrentReviews);
            Assert.Empty(after.Items[0].AcceptedRequirementCodes);
            Assert.All(after.Coverage, rule => Assert.False(rule.Covered));
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
            var audits = await db.AuditLogEntries.Where(e => e.EntityId == first.Id.ToString()).ToArrayAsync();
            Assert.Equal(4, audits.Length);
            var metadata = JsonDocument.Parse(audits.Single(e => e.Summary == "ExternalReferenceReviewed").MetadataJson!).RootElement;
            Assert.Equal("Inspection", metadata.GetProperty("acceptedRequirementCodes").GetString());
        }
    }

    [Fact]
    public async Task Coverage_expires_at_utc_due_date_and_stays_separate_from_other_tenants()
    {
        policy.Requirements = [new("Inspection", 1)];
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create with { RequirementCodes = ["Inspection"] }, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        await Send(client, custodian, Route(id, "confirm-mapping"), Command(), 204);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Send(client, reviewer, Route(id, "review"),
            new ExternalReferenceCommand(2, Binding, "Reviewed", today.AddDays(5), ["Inspection"]), 204);
        Assert.True((await List(client, custodian)).Coverage.Single().Covered);
        var otherPath = Collection.Replace(clause.ToString(), otherClause.ToString());
        var otherList = await Send(client, custodian, otherPath, null, 200, other);
        Assert.Empty(otherList.GetProperty("coverage").EnumerateArray());
        Assert.DoesNotContain("Inspection", otherList.ToString());
        await Send(client, custodian, otherPath,
            new CreateExternalReference(Replacement, Guid.NewGuid(), otherCustodian, otherReviewer, ["Inspection"]), 400, other);
        await Update(factory, db =>
        {
            db.Entry(db.Set<ExternalReferenceRecord>().Single()).Property(r => r.DueAt).CurrentValue = today;
        });
        var expired = await List(client, reviewer);
        Assert.Equal("Overdue", expired.Items.Single().State);
        Assert.Empty(expired.Items.Single().AcceptedRequirementCodes);
        Assert.False(expired.Coverage.Single().Covered);
        await Send(client, reviewer, Route(id, "review"), new ExternalReferenceCommand(3, Binding, "UnableToReview"), 204);
        Assert.False((await List(client, custodian)).Coverage.Single().Covered);
    }

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Existing_review_needs_deliberate_classification_and_new_review()
    {
        await using var factory = Factory(postgres: true);
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        var mapping = Route(id, "confirm-mapping");
        await Send(client, custodian, mapping, Command(), 204);
        var due = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        await Send(client, reviewer, Route(id, "review"), new ExternalReferenceCommand(2, Binding, "Reviewed", due), 204);
        policy.Requirements = [new("Inspection", 1), new("Training", 1)];
        policy.CurrentBinding = Replacement;
        var prior = await List(client, reviewer);
        Assert.Equal("ReconfirmationRequired", prior.Items.Single().State);
        Assert.Empty(prior.Items.Single().RequirementCodes);
        Assert.All(prior.Coverage, rule => Assert.False(rule.Covered));
        await Send(client, custodian, mapping, new { revision = 3, policyBinding = Replacement }, 400);
        var assign = new { revision = 3, policyBinding = Replacement, requirementCodes = new[] { "Inspection", "Training" } };
        await Send(client, reviewer, mapping, assign, 403);
        await Send(client, custodian, mapping, assign, 204);
        Assert.All((await List(client, reviewer)).Coverage, rule => Assert.False(rule.Covered));
        await Send(client, reviewer, Route(id, "review"),
            new ExternalReferenceCommand(4, Replacement, "Reviewed", due, ["Inspection", "Training"]), 204);
        Assert.All((await List(client, reviewer)).Coverage, rule => Assert.True(rule.Covered));
        policy.CurrentBinding = Binding;
        policy.Requirements = [new("Training", 1)];
        var stale = await List(client, custodian);
        Assert.False(stale.Coverage.Single().Covered);
        Assert.Equal("ReissueRequired", stale.Items.Single().State);
        Assert.DoesNotContain("Inspection", JsonSerializer.Serialize(stale));
        await Send(client, custodian, Route(id, "retire"), Command(5), 204);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        var entries = await db.AuditLogEntries.Where(e => e.EntityId == id.ToString()).ToListAsync();
        Assert.DoesNotContain("Inspection", entries.Single(e => e.Summary == "ExternalReferenceRetired").MetadataJson);
        Assert.Contains(entries, e => e.Summary == "ExternalReferenceReviewed" && e.MetadataJson!.Contains("Inspection"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_the_assigned_actor_can_disclose_at_each_stage_and_attest(bool portal)
    {
        policy.PortalEnabled = portal;
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var item = Assert.Single((await List(client, custodian)).Items);
        Assert.True(item.CanReveal && item.CanConfirmMapping);
        Assert.Equal(portal, item.CanPreparePortal);
        Assert.False((await List(client, reviewer)).Items.Single().CanReveal);
        foreach (var action in new[] { "confirm-mapping", "prepare-portal", "reveal-code" })
            await Send(client, reviewer, Route(item.Id, action), Command(), 403);
        var reveal = await Send(client, custodian, Route(item.Id, "reveal-code"), Command(), 200);
        var code = Assert.Single(reveal.EnumerateObject());
        Assert.Equal("code", code.Name);
        Assert.NotEqual(item.Id, code.Value.GetGuid());
        Assert.Equal(4, code.Value.GetGuid().Version);
        var prepared = await Send(client, custodian, Route(item.Id, "prepare-portal"), Command(), portal ? 200 : 403);
        if (portal)
        {
            Assert.Equal(2, prepared.EnumerateObject().Count());
            Assert.Equal(Portal, prepared.GetProperty("url").GetString());
            Assert.InRange(prepared.GetProperty("expiresAt").GetDateTimeOffset(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(30));
        }
        await Send(client, custodian, Route(item.Id, "confirm-mapping"), Command(), 204);
        await Send(client, custodian, Route(item.Id, "confirm-mapping"), Command(), 409);
        await Send(client, custodian, Route(item.Id, "reveal-code"), Command(2), 403);
        await Send(client, replacement, Route(item.Id, "reveal-code"), Command(2), 403);
        var reviewerCode = await Send(client, reviewer, Route(item.Id, "reveal-code"), Command(2), 200);
        Assert.True(code.Value.GetGuid() == reviewerCode.GetProperty("code").GetGuid());
        var review = Route(item.Id, "review");
        await Send(client, replacement, review, new ExternalReferenceCommand(2, Binding, "UnableToReview"), 403);
        await Send(client, reviewer, review, new ExternalReferenceCommand(2, Binding, "UnableToReview"), 204);
        Assert.True((await List(client, reviewer)).Items.Single().CanReview);
        await Send(client, reviewer, review, new ExternalReferenceCommand(3, Binding, "NeedsAttention"), 204);
        await Send(client, reviewer, Route(item.Id, "reveal-code"), Command(4), 403);
        await Send(client, custodian, Route(item.Id, "confirm-mapping"), Command(4), 204);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Send(client, reviewer, review, new ExternalReferenceCommand(5, Binding, "Reviewed", today), 400);
        await Send(client, reviewer, review, new ExternalReferenceCommand(5, Binding, "Reviewed", today.AddDays(7)), 204);
        var list = await List(client, custodian);
        Assert.Equal("Reviewed", Assert.Single(list.Items).State);
        AssertNoDisclosure(JsonSerializer.Serialize(list), code.Value.GetString()!);
        await Send(client, custodian, Route(item.Id, "retire"), Command(6), 204);
        await Send(client, reviewer, Route(item.Id, "reveal-code"), Command(7), 403);
        await Send(client, custodian, Collection, Create, 204);
        var next = (await List(client, custodian)).Items.Single(i => i.State == "PendingMapping");
        var nextCode = await Send(client, custodian, Route(next.Id, "reveal-code"), Command(), 200);
        Assert.True(code.Value.GetGuid() != nextCode.GetProperty("code").GetGuid());
        if (portal)
        {
            var nextPage = await Send(client, custodian, Route(next.Id, "prepare-portal"), Command(), 200);
            Assert.Equal(Portal, nextPage.GetProperty("url").GetString());
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        var events = await db.AuditLogEntries.Where(e => e.TenantId == tenant).ToListAsync();
        var reviewed = Assert.Single(events, e => e.Summary == "ExternalReferenceReviewed");
        using var details = JsonDocument.Parse(reviewed.MetadataJson);
        Assert.Equal("1", details.RootElement.GetProperty("policyRevision").GetString());
        Assert.Equal(today.AddDays(7).ToString("O"), details.RootElement.GetProperty("reviewDueAt").GetString());
        Assert.Equal(3, events.Count(e => e.Summary == "ReferenceCodeRevealed"));
        Assert.Equal(portal ? 2 : 0, events.Count(e => e.Summary == "PortalHandoffPrepared"));
        Assert.DoesNotContain(events, e => e.Summary.Contains("DocumentViewed"));
        var audit = JsonSerializer.Serialize(events);
        AssertNoDisclosure(audit, code.Value.GetString()!);
        AssertNoDisclosure(string.Join('\n', logs.Entries), code.Value.GetString()!);
        Assert.Empty(await db.EvidenceItems.Where(x => x.TenantId == tenant).ToArrayAsync());
        Assert.False(await db.Set<ExtractionJobEntity>().AnyAsync(x => x.TenantId == tenant));
        Assert.False(await db.Reports.AnyAsync(x => x.TenantId == tenant));
        Assert.False(await db.ReportExports.AnyAsync(x => x.TenantId == tenant));
        Assert.False(await db.NotificationDeliveries.AnyAsync(x => x.TenantId == tenant));
    }

    // Avoid printing a disclosure or the captured logs in a failing assertion.
    private static void AssertNoDisclosure(string text, string marker) =>
        Assert.False(text.Contains(marker) || text.Contains(Portal));

    private sealed record ProjectionActor(Guid TenantId, Guid UserId) : ICurrentTenantContext
    {
        public string UserEmail => "synthetic@example.invalid";
    }

    [Fact]
    public async Task Generic_search_report_snapshots_and_retrieval_never_project_a_disclosed_code_or_destination()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = Assert.Single((await List(client, custodian)).Items).Id;
        var reveal = await Send(client, custodian, Route(id, "reveal-code"), Command(), 200);
        await Send(client, custodian, Route(id, "prepare-portal"), Command(), 200);
        var marker = reveal.GetProperty("code").GetString()!;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        var actor = new ProjectionActor(tenant, custodian);
        var contract = await db.Set<ContractClauseEntity>().SingleAsync(c => c.Id == clause);
        var matrix = await new EfContractObligationMatrixRepository(db, actor).ListCurrentTenantAsync(contract.ContractId);
        Assert.Single(matrix!);
        AssertNoDisclosure(JsonSerializer.Serialize(matrix), marker);
        var metadata = new EfEvidenceMetadataRepository(db, actor);
        Assert.Empty(await metadata.ListCurrentTenantAsync(new EvidenceMetadataQuery(null)));
        var reports = new EfReportRepository(db, actor, scope.ServiceProvider.GetRequiredService<TenantDataHandlingModePolicyService>());
        await reports.GenerateComplianceStatusReportAsync(custodian);
        var report = await db.Reports.SingleAsync(r => r.TenantId == tenant);
        AssertNoDisclosure(report.SnapshotJson + report.ExportHtml, marker);
        var search = new EfAiRetrievalSourceRepository(db, actor);
        var batch = await search.SearchSourcesAsync(new(tenant, "synthetic", "Evidence", AiRetrievalSourceAccess.All, 32));
        Assert.NotEmpty(batch.Sources);
        AssertNoDisclosure(JsonSerializer.Serialize(batch.Sources), marker);
    }

    [Fact]
    public async Task Every_route_rechecks_scope_membership_permission_and_policy_without_mutating_on_denial()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        var secondCollection = Collection.Replace(clause.ToString(), second.ToString());
        Assert.Empty((await Send(client, custodian, secondCollection, null, 200)).GetProperty("items").EnumerateArray());
        await Send(client, custodian, Collection, Create with { ReviewerMembershipId = custodianId }, 400);
        await Send(client, custodian, Collection, Create with { CustodianMembershipId = Guid.NewGuid() }, 400);
        await Send(client, custodian, Collection, Create with { PolicyBinding = Replacement }, 409);
        foreach (var (path, body) in AllRequests(id))
        {
            await Send(client, null, path, body, 401);
            await Send(client, custodian, path, body, 404, other);
            policy.Enabled = false;
            await Send(client, custodian, path, body, 404);
            policy.Enabled = true;
        }

        await Update(factory, db => db.TenantMemberships.Single(m => m.Id == custodianId).RoleName = RoleCatalog.Advisor);
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 403);
        await Update(factory, db => db.TenantMemberships.Single(m => m.Id == custodianId).Status = MembershipStatus.Suspended);
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 403);
        await Update(factory, db =>
        {
            var member = db.TenantMemberships.Single(m => m.Id == custodianId);
            member.Status = MembershipStatus.Active;
            member.RoleName = RoleCatalog.Owner;
            db.Set<ContractClauseEntity>().Single(c => c.Id == clause).RemovedAt = DateTimeOffset.UtcNow;
        });
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 404);
        await Update(factory, db =>
        {
            var parent = db.Set<ContractClauseEntity>().Include(c => c.Contract).Single(c => c.Id == clause);
            parent.RemovedAt = null;
            parent.Contract!.Status = ContractStatus.Archived;
        });
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 404);
        foreach (var posture in Enum.GetValues<DataHandlingPosture>().Where(p => p != DataHandlingPosture.NoFciOrCui))
        {
            await Update(factory, db =>
            {
                var contract = db.Set<ContractClauseEntity>().Include(c => c.Contract).Single(c => c.Id == clause).Contract!;
                contract.Status = ContractStatus.Active;
                contract.DataHandlingPosture = posture;
            });
            foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 404);
        }
        await AssertUnchanged(factory);
    }

    [Fact]
    public async Task One_operator_in_two_tenants_has_independent_modes_codes_and_revocation()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        var otherPath = Collection.Replace(clause.ToString(), otherClause.ToString());
        var otherCreate = new CreateExternalReference(Replacement, Guid.NewGuid(), otherCustodian, otherReviewer);
        await Send(client, custodian, Collection, Create, 204);
        await Send(client, custodian, Collection, Create with { ReviewerMembershipId = otherReviewer }, 400);
        await Send(client, custodian, otherPath, otherCreate, 204, other);
        var first = await List(client, custodian);
        var manual = await Send(client, custodian, otherPath, null, 200, other);
        Assert.Equal("ApprovedPortal", first.Mode);
        Assert.Equal("ManualLookup", manual.GetProperty("mode").GetString());
        var otherId = manual.GetProperty("items")[0].GetProperty("id").GetGuid();
        var command = new { revision = 1, policyBinding = Replacement };
        await Send(client, custodian, Route(otherId, "prepare-portal"), command, 403, other);
        var before = await Send(client, custodian, Route(otherId, "reveal-code"), command, 200, other);
        var firstId = first.Items.Single().Id;
        var original = await Send(client, custodian, Route(firstId, "reveal-code"), Command(), 200);
        Assert.True(before.GetProperty("code").GetGuid() != original.GetProperty("code").GetGuid());
        await Update(factory, db =>
        {
            db.Tenants.Single(t => t.Id == other).Name = "Renamed manual workspace";
            db.TenantMemberships.Single(m => m.Id == custodianId).Status = MembershipStatus.Suspended;
        });
        await Send(client, custodian, Route(firstId, "reveal-code"), Command(), 403);
        await Send(client, custodian, Route(firstId, "reveal-code"), command, 404, other);
        var after = await Send(client, custodian, Route(otherId, "reveal-code"), command, 200, other);
        Assert.True(before.GetProperty("code").GetGuid() == after.GetProperty("code").GetGuid());
        await Send(client, custodian, Route(otherId, "prepare-portal"), command, 403, other);
    }

    [Fact]
    public async Task Current_role_controls_eligibility_even_when_the_caller_claims_owner()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Update(factory, db =>
        {
            db.TenantMemberships.Single(m => m.Id == custodianId).RoleName = RoleCatalog.Contributor;
            db.TenantMemberships.Single(m => m.Id == reviewerId).RoleName = RoleCatalog.ComplianceManager;
            db.TenantMemberships.Single(m => m.Id == replacementId).RoleName = RoleCatalog.Auditor;
        });
        var list = await List(client, custodian);
        Assert.DoesNotContain(list.Custodians, c => c.MembershipId == replacementId);
        Assert.Equal(reviewerId, Assert.Single(list.Reviewers).MembershipId);
        await Send(client, custodian, Collection, Create with { ReviewerMembershipId = replacementId }, 400);
        await Send(client, custodian, Collection, Create, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        foreach (var (path, body) in AllRequests(id)) await Send(client, replacement, path, body, 403);
        await Send(client, custodian, Route(id, "confirm-mapping"), Command(), 204);
        var decision = new ExternalReferenceCommand(2, Binding, "UnableToReview");
        await Send(client, custodian, Route(id, "review"), decision, 403);
        await Send(client, reviewer, Route(id, "review"), decision, 204);
        await Update(factory, db => db.TenantMemberships.Single(m => m.Id == reviewerId).RoleName = RoleCatalog.Contributor);
        await Send(client, reviewer, Route(id, "reveal-code"), Command(3), 403);
        await Send(client, reviewer, Route(id, "review"), decision with { Revision = 3 }, 403);
        Assert.False((await List(client, reviewer)).Items.Single().CanReview);
    }

    [Fact]
    public async Task Missing_acknowledgements_and_non_NoCui_tenants_cannot_access_existing_references()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        await Update(factory, db => db.NoCuiAcknowledgements.Single(a => a.UserId == custodian && a.TenantId == tenant).NoticeVersion = "old");
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 403);
        await Update(factory, db =>
        {
            db.NoCuiAcknowledgements.Single(a => a.UserId == custodian && a.TenantId == tenant).NoticeVersion = NoCuiNotice.CurrentVersion;
            db.DataHandlingNoticeAcknowledgements.Single(a => a.UserId == custodian && a.TenantId == tenant &&
                a.WorkflowContext == "EvidenceUpload").NoticeVersion = "old";
        });
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 428);
        await Update(factory, db =>
        {
            db.Tenants.Single(t => t.Id == tenant).DataPosture = TenantDataPosture.DemoSandbox;
        });
        foreach (var (path, body) in AllRequests(id)) await Send(client, custodian, path, body, 403);
        await AssertUnchanged(factory);
    }

    [Fact]
    public async Task Route_and_header_misuse_cannot_copy_lookup_codes_to_logs_errors_or_audit()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = Assert.Single((await List(client, custodian)).Items).Id;
        var reveal = await Send(client, custodian, Route(id, "reveal-code"), Command(), 200);
        var marker = reveal.GetProperty("code").GetGuid();
        await Update(factory, db => db.TenantMemberships.Single(m => m.Id == replacementId).RoleName = RoleCatalog.Auditor);

        async Task<string> Check(Guid actor, string path, object? body, int status)
        {
            using var request = Request(actor, path, body);
            request.Headers.Add("X-Correlation-ID", marker.ToString());
            request.Headers.Add("traceparent", $"00-{marker:N}-123456789abcdef0-01");
            request.Headers.Add("User-Agent", $"synthetic/{marker}");
            request.Headers.Add("X-Forwarded-For", marker.ToString());
            using var response = await client.SendAsync(request);
            Assert.Equal(status, (int)response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            AssertNoDisclosure(text + response.Headers, marker.ToString());
            AssertNoDisclosure(text + response.Headers, marker.ToString("N"));
            var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            Assert.True(Guid.TryParseExact(correlation, "N", out var generated) && generated != marker);
            if (status >= 400)
            {
                var problem = JsonSerializer.Deserialize<JsonElement>(text);
                Assert.Equal(correlation, problem.GetProperty("correlationId").GetString());
                Assert.Equal(correlation, problem.GetProperty("traceId").GetString());
            }
            return correlation;
        }

        await Check(custodian, Collection.Replace(obligation, marker.ToString()), null, 404);
        await Check(custodian, Route(marker, "reveal-code"), Command(), 404);
        var denial = await Check(replacement, Route(marker, "retire"), Command(), 403);
        var success = await Check(custodian, Route(id, "confirm-mapping"), Command(), 204);
        Assert.NotEqual(denial, success);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        var audits = await db.AuditLogEntries.Where(e => e.TenantId == tenant).ToListAsync();
        AssertNoDisclosure(JsonSerializer.Serialize(audits), marker.ToString());
        Assert.Contains(audits, e => e.Action == AuditAction.Rejected && e.CorrelationId == denial);
        Assert.Contains(audits, e => e.Action == AuditAction.Updated && e.CorrelationId == success);
        AssertNoDisclosure(string.Join('\n', logs.Entries), marker.ToString());
        Assert.Contains(logs.Entries, entry => entry.Contains(denial) && entry.Contains("external-references"));
    }

    [Fact]
    public async Task Rejects_untrusted_fields_duplicates_and_invalid_bodies_without_echoing_them()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        foreach (var (path, body) in AllRequests(id))
        {
            await Send(client, custodian, path + "?marker=untrusted", body, 400);
            var json = JsonSerializer.Serialize(body ?? Create, JsonSerializerOptions.Web);
            await Send(client, custodian, path, json.Insert(1, "\"url\":\"https://untrusted.invalid/\","), 400);
            await Send(client, custodian, path, json.Insert(1, $"\"policyBinding\":\"{Binding}\","), 400);
            await Send(client, custodian, path, json.Insert(1, "\"PolicyBinding\":null,"), 400);
            await Send(client, custodian, path, new StringContent(json, Encoding.UTF8, "text/plain"), 400);
            await Send(client, custodian, path, json + new string(' ', 2048), 400);
            await Send(client, custodian, path, "{", 400);
        }
        await Send(client, reviewer, Route(id, "review"), new ExternalReferenceCommand(1, Binding, "untrusted"), 400);
        await Send(client, custodian, Route(id, "retire"), new ExternalReferenceCommand(1, Binding), 400);
        using var get = Request(custodian, Collection, null);
        get.Content = JsonContent.Create(new { marker = "untrusted.invalid" });
        using var response = await client.SendAsync(get);
        Assert.Equal(400, (int)response.StatusCode);
        Assert.Contains(logs.Entries, message => message.Contains("API request failed"));
        AssertNoDisclosure(string.Join('\n', logs.Entries), "untrusted.invalid");
        await AssertUnchanged(factory);
    }

    [Fact]
    public async Task Policy_replacement_requires_new_confirmation_and_review_and_handover_preserves_the_original()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = (await List(client, custodian)).Items.Single().Id;
        var confirm = Route(id, "confirm-mapping");
        var due = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10));
        await Send(client, custodian, confirm, Command(), 204);
        await Send(client, reviewer, Route(id, "review"), new ExternalReferenceCommand(2, Binding, "Reviewed", due), 204);
        policy.PortalEnabled = false;
        policy.CurrentBinding = Replacement;
        var stale = Assert.Single((await List(client, custodian)).Items);
        Assert.Equal("ReconfirmationRequired", stale.State);
        Assert.Null(stale.ReviewDueAt);
        Assert.False(stale.CanPreparePortal);
        await Send(client, custodian, confirm, Command(3), 409);
        await Send(client, custodian, confirm, new { revision = 3, policyBinding = Replacement }, 204);
        Assert.True((await List(client, reviewer)).Items.Single().CanReview);
        await Update(factory, db =>
        {
            db.Tenants.Single(t => t.Id == tenant).Name = "Renamed tenant";
            db.TenantMemberships.Single(m => m.Id == reviewerId).Status = MembershipStatus.Deactivated;
        });
        var current = new { revision = 4, policyBinding = Replacement };
        await Send(client, reviewer, Route(id, "reveal-code"), current, 403);
        await Send(client, replacement, Route(id, "reveal-code"), current, 403);
        await Send(client, custodian, Route(id, "retire"), current, 204);
        await Send(client, custodian, Collection, Create with { PolicyBinding = Replacement, ReviewerMembershipId = replacementId }, 204);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        var old = await db.Set<ExternalReferenceRecord>().SingleAsync(r => r.Id == id);
        Assert.Equal(reviewerId, old.ReviewerMembershipId);
        Assert.Equal("Retired", old.State);
        Assert.True(await db.AuditLogEntries.AnyAsync(e => e.EntityId == id.ToString() && e.ActorUserId == reviewer));
    }

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Postgres_reactivating_the_same_membership_requires_retirement_and_fresh_assignment()
    {
        await using var factory = Factory(postgres: true);
        using var client = factory.CreateClient();
        await Send(client, custodian, Collection, Create, 204);
        var id = Assert.Single((await List(client, custodian)).Items).Id;
        await Send(client, custodian, Route(id, "confirm-mapping"), Command(), 204);
        Assert.True(Assert.Single((await List(client, reviewer)).Items).CanReview);
        await Update(factory, db => db.TenantMemberships.Single(m => m.Id == reviewerId).Status = MembershipStatus.Suspended);
        await Send(client, reviewer, Route(id, "reveal-code"), Command(2), 403);
        await Update(factory, db => db.TenantMemberships.Single(m => m.Id == reviewerId).Status = MembershipStatus.Active);

        foreach (var actor in new[] { reviewer, custodian })
        {
            var stale = Assert.Single((await List(client, actor)).Items);
            Assert.Equal("ReissueRequired", stale.State);
            Assert.Null(stale.ReviewDueAt);
            Assert.False(stale.CanReveal || stale.CanPreparePortal || stale.CanConfirmMapping || stale.CanReview);
            Assert.True(stale.CanRetire);
            foreach (var action in new[] { "reveal-code", "prepare-portal", "confirm-mapping" })
                await Send(client, actor, Route(id, action), Command(2), 403);
            await Send(client, actor, Route(id, "review"), new ExternalReferenceCommand(2, Binding, "UnableToReview"), 403);
        }
        await Send(client, reviewer, Route(id, "retire"), Command(2), 204);
        await Send(client, custodian, Collection, Create, 204);
        var rows = (await List(client, custodian)).Items;
        Assert.Equal("Retired", rows.Single(x => x.Id == id).State);
        Assert.True(rows.Single(x => x.Id != id).CanConfirmMapping);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        Assert.Equal(4, await db.AuditLogEntries.CountAsync(e => e.TenantId == tenant));
    }

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Postgres_rolls_back_failed_audits_withholds_disclosures_and_serializes_concurrent_changes()
    {
        await using var factory = Factory(postgres: true);
        using var client = factory.CreateClient();
        var create = Create;
        fault.Enabled = true;
        await Send(client, custodian, Collection, create, 500);
        Assert.Empty((await List(client, custodian)).Items);
        fault.Enabled = false;
        await Send(client, custodian, Collection, create, 204);
        await Send(client, custodian, Collection, create, 409);
        var id = (await List(client, custodian)).Items.Single().Id;
        fault.Enabled = true;
        foreach (var action in new[] { "reveal-code", "prepare-portal", "confirm-mapping", "retire" })
            await Send(client, custodian, Route(id, action), Command(), 500);
        await AssertUnchanged(factory);
        fault.Enabled = false;
        var attempts = await Task.WhenAll(new[] { "confirm-mapping", "retire" }.Select(async action =>
        {
            using var request = Request(custodian, Route(id, action), Command());
            using var response = await client.SendAsync(request);
            return (int)response.StatusCode;
        }));
        Assert.Equal([204, 409], attempts.Order().ToArray());
        Assert.Equal(2, Assert.Single((await List(client, custodian)).Items).Revision);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        Assert.Equal(2, await db.AuditLogEntries.CountAsync(e => e.TenantId == tenant));

        await Send(client, custodian, Collection, Create, 204);
        var pending = (await List(client, custodian)).Items.Single(x => x.State == "PendingMapping");
        await Send(client, custodian, Route(pending.Id, "confirm-mapping"), Command(), 204);
        var reviewPath = Route(pending.Id, "review");
        var due = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        var review = new ExternalReferenceCommand(2, Binding, "Reviewed", due);
        fault.Enabled = true;
        await Send(client, reviewer, reviewPath, review, 500);
        var unchanged = (await List(client, reviewer)).Items.Single(x => x.Id == pending.Id);
        Assert.Equal("MappingConfirmed", unchanged.State);
        Assert.Equal(2, unchanged.Revision);
        Assert.Null(unchanged.ReviewDueAt);
        Assert.Equal(4, await db.AuditLogEntries.CountAsync(e => e.TenantId == tenant));
        fault.Enabled = false;

        using var reviewRequest = Request(reviewer, reviewPath, review);
        using var retireRequest = Request(custodian, Route(pending.Id, "retire"), Command(2));
        var reviewTask = client.SendAsync(reviewRequest);
        var retireTask = client.SendAsync(retireRequest);
        await Task.WhenAll(reviewTask, retireTask);
        using var reviewed = await reviewTask;
        using var retired = await retireTask;
        Assert.Equal([204, 409], new[] { (int)reviewed.StatusCode, (int)retired.StatusCode }.Order().ToArray());
        var final = (await List(client, custodian)).Items.Single(x => x.Id == pending.Id);
        Assert.Equal(3, final.Revision);
        var reviewWon = (int)reviewed.StatusCode == 204;
        Assert.Equal(reviewWon ? "Reviewed" : "Retired", final.State);
        Assert.Equal(reviewWon ? due : (DateOnly?)null, final.ReviewDueAt);
        Assert.Equal(5, await db.AuditLogEntries.CountAsync(e => e.TenantId == tenant));
    }

    private IEnumerable<(string Path, object? Body)> AllRequests(Guid id)
    {
        yield return (Collection, null);
        yield return (Collection, Create);
        foreach (var action in Actions)
            yield return (Route(id, action), action == "review" ? new ExternalReferenceCommand(1, Binding, "NeedsAttention") : Command());
    }

    private async Task AssertUnchanged(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        var row = await db.Set<ExternalReferenceRecord>().SingleAsync(r => r.TenantId == tenant || r.TenantId == other);
        Assert.Equal(1, row.Revision);
        Assert.Equal("PendingMapping", row.State);
        Assert.Equal(1, await db.AuditLogEntries.CountAsync(e => e.TenantId == tenant || e.TenantId == other));
        Assert.False(await db.NotificationDeliveries.AnyAsync(e => e.TenantId == tenant || e.TenantId == other));
    }

    private static async Task Update(WebApplicationFactory<Program> factory, Action<GccsDbContext> change)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        change(db);
        await db.SaveChangesAsync();
    }

    private async Task<ExternalReferenceList> List(HttpClient client, Guid actor) =>
        (await Send(client, actor, Collection, null, 200)).Deserialize<ExternalReferenceList>(JsonSerializerOptions.Web)!;

    private HttpRequestMessage Request(Guid? actor, string path, object? body, Guid? selectedTenant = null)
    {
        var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (actor is not null)
        {
            request.Headers.Add("X-Gccs-Dev-Auth", "true");
            request.Headers.Add("X-Gccs-Dev-Tenant", (selectedTenant ?? tenant).ToString());
            request.Headers.Add("X-Gccs-Dev-User", actor.ToString());
        }
        request.Content = body switch
        {
            null => null,
            HttpContent content => content,
            string json => new StringContent(json, Encoding.UTF8, "application/json"),
            _ => JsonContent.Create(body)
        };
        return request;
    }

    private async Task<JsonElement> Send(HttpClient client, Guid? actor, string path, object? body, int expected, Guid? selectedTenant = null)
    {
        using var request = Request(actor, path, body, selectedTenant);
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var text = await response.Content.ReadAsStringAsync();
        if (expected == 204)
        {
            Assert.Empty(text);
            return default;
        }
        var json = JsonSerializer.Deserialize<JsonElement>(text);
        if (expected >= 400)
        {
            Assert.True(json.TryGetProperty("errorCode", out _));
            Assert.False(text.Contains("untrusted") || text.Contains(Portal) || json.TryGetProperty("code", out _));
        }
        if (path == Collection) Assert.False(text.Contains(Portal) || text.Contains("\"code\"", StringComparison.OrdinalIgnoreCase));
        return json;
    }

    [Theory]
    [InlineData("ApprovedPortal")]
    [InlineData("ManualLookup")]
    public void Renewal_window_opens_exactly_168_hours_before_expiry(string mode)
    {
        var expiry = DateTimeOffset.UtcNow;
        var policy = new ExternalReferencePolicy(mode, 1, Binding, mode == "ApprovedPortal" ? Portal : null, expiry);
        Assert.False(policy.RenewalWindowOpen(expiry.AddHours(-168).AddTicks(-1)));
        Assert.True(policy.RenewalWindowOpen(expiry.AddHours(-168)));
        Assert.True(policy.RenewalWindowOpen(expiry.AddHours(1)));
    }

    private const string AdminPath = "/api/external-references/administration";

    [Fact]
    public async Task Administration_is_unavailable_without_explicit_registration()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        await Send(client, custodian, AdminPath, null, 404);
        foreach (var path in new[] { "request", "approve", "withdraw", "suspend" })
            await Send(client, custodian, AdminPath + "/" + path, new { binding = Binding }, 404);
    }

    // This test appends a global fixture. Never use the shared PostgreSQL test connection for it.
    private sealed class PolicyDatabaseFactAttribute : FactAttribute
    {
        public PolicyDatabaseFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GCCS_TEST_POLICY_DATABASE")))
                Skip = "Supply an isolated, disposable evidence_policy_test database.";
        }
    }

    [PolicyDatabaseFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Administration_enforces_two_people_scope_expiry_atomicity_and_suspension()
    {
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GCCS_TEST_POLICY_DATABASE"));
        Assert.Equal("evidence_policy_test", connection.Database);
        Assert.True(connection.Host is "127.0.0.1" or "localhost" || connection.Host!.StartsWith('/'));
        await using var factory = Factory(postgres: true, administrationDatabase: connection.ConnectionString);
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        await Update(factory, context => context.TenantMemberships.Single(m => m.Id == reviewerId).RoleName = RoleCatalog.Admin);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO gccs.external_reference_policies(payload) VALUES ('Enabled')");
        async Task<AdministrationView> Read(Guid user, Guid? target = null) =>
            (await Send(client, user, AdminPath, null, 200, target)).Deserialize<AdministrationView>(JsonSerializerOptions.Web)!;
        await SeedPolicy(db, tenant, clause, false);
        await SeedPolicy(db, other, otherClause, true);
        var alpha = await Read(custodian);
        Assert.Equal("Active", alpha.Status);
        var beta = await Read(custodian, other);
        Assert.Equal("Expired", beta.Status);
        Assert.DoesNotContain("sharepoint", JsonSerializer.Serialize(beta));
        Assert.DoesNotContain(obligation, JsonSerializer.Serialize(alpha));
        var command = new { binding = alpha.Binding };
        await Send(client, custodian, Collection, Create with { PolicyBinding = alpha.Binding! }, 204);
        var reference = Assert.Single((await List(client, custodian)).Items);
        var revision = new { revision = 1, policyBinding = alpha.Binding };
        await Send(client, custodian, Route(reference.Id, "confirm-mapping"), revision, 204);
        await Send(client, reviewer, Route(reference.Id, "review"), new ExternalReferenceCommand(2,
            alpha.Binding!, "Reviewed", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5))), 204);
        foreach (var role in new[] { RoleCatalog.ComplianceManager, RoleCatalog.Contributor, RoleCatalog.Advisor, RoleCatalog.Auditor })
        {
            await Update(factory, context => context.TenantMemberships.Single(m => m.Id == replacementId).RoleName = role);
            await Send(client, replacement, AdminPath, null, 403);
            foreach (var path in new[] { "request", "approve", "withdraw", "suspend" })
                await Send(client, replacement, AdminPath + "/" + path, command, 403);
        }
        foreach (var path in new[] { "request", "approve", "withdraw", "suspend" })
        {
            await Send(client, custodian, AdminPath + "/" + path, new { binding = alpha.Binding, url = "untrusted" }, 400);
            await Send(client, custodian, AdminPath + "/" + path + "?x=untrusted", command, 400);
        }
        await Send(client, custodian, AdminPath + "/request", command, 409, other);
        await Send(client, custodian, AdminPath + "/suspend", command, 409, other);
        fault.Enabled = true;
        await Send(client, custodian, AdminPath + "/request", command, 500);
        fault.Enabled = false;
        Assert.Empty((await Read(custodian)).History);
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
        await Send(client, custodian, AdminPath + "/request", command, 204);
        var before = await Read(custodian);
        Assert.True(before.Pending!.CanWithdraw);
        Assert.Equal("Synthetic requester", before.Pending.RequesterName);
        Assert.False((await Read(reviewer)).Pending!.CanWithdraw);
        var withdrawal = new { binding = alpha.Binding, requestId = before.Pending.Id };
        await Send(client, custodian, AdminPath + "/withdraw", command, 400);
        await Send(client, reviewer, AdminPath + "/withdraw", withdrawal, 409);
        await Send(client, custodian, AdminPath + "/withdraw", withdrawal, 409, other);
        fault.Enabled = true;
        await Send(client, custodian, AdminPath + "/withdraw", withdrawal, 500);
        fault.Enabled = false;
        Assert.Equal(before.Pending, (await Read(custodian)).Pending);
        await Race(custodian, "/withdraw", withdrawal);
        var withdrawn = await Read(custodian);
        Assert.Null(withdrawn.Pending);
        Assert.Equal(alpha.Binding, withdrawn.Binding);
        Assert.Equal("Withdrawn", withdrawn.History[0].Action);
        Assert.Equal("Synthetic requester", withdrawn.History[0].ActorName);
        await Send(client, reviewer, AdminPath + "/approve", withdrawal, 409);
        await Race(custodian, "/request", command);
        await Send(client, custodian, AdminPath + "/withdraw", withdrawal, 409);
        await Send(client, custodian, AdminPath + "/request", command, 409);
        var pending = await Read(custodian);
        Assert.False(pending.CanApprove);
        Assert.True((await Read(reviewer)).CanApprove);
        var approval = new { binding = alpha.Binding, requestId = pending.Pending!.Id };
        await Send(client, custodian, AdminPath + "/approve", approval, 409);
        await Send(client, reviewer, AdminPath + "/approve", approval, 409, other);
        Assert.Empty((await Read(reviewer, other)).History);
        fault.Enabled = true;
        await Send(client, reviewer, AdminPath + "/approve", approval, 500);
        await Send(client, reviewer, AdminPath + "/suspend", command, 500);
        fault.Enabled = false;
        Assert.Equal(3, (await Read(custodian)).History.Length);
        Assert.Equal(alpha.Binding, (await Read(custodian)).Binding);
        await Race(reviewer, "/approve", approval);
        await Send(client, reviewer, AdminPath + "/approve", approval, 409);
        var renewed = await Read(reviewer);
        Assert.Equal(pending.Pending.ProposedExpiry, renewed.ExpiresAt);
        Assert.Equal(1, renewed.ReconfirmationCount);
        Assert.Equal("Synthetic approver", renewed.History[0].ActorName);
        Assert.False(renewed.CanRequest);
        await Send(client, reviewer, AdminPath + "/request", new { binding = renewed.Binding }, 409);
        Assert.Equal("ReconfirmationRequired", Assert.Single((await List(client, custodian)).Items).State);
        Assert.Equal("Reviewed", (await db.Set<ExternalReferenceRecord>().AsNoTracking().SingleAsync(r => r.Id == reference.Id)).State);
        await Send(client, custodian, AdminPath + "/request", new { binding = beta.Binding }, 204, other);
        var betaRequest = (await Read(reviewer, other)).Pending!;
        await Update(factory, context => context.TenantMemberships.Single(m => m.Id == otherCustodian).Status = MembershipStatus.Suspended);
        await Send(client, reviewer, AdminPath + "/approve", new { binding = beta.Binding, requestId = betaRequest.Id }, 409, other);
        await Update(factory, context => context.TenantMemberships.Single(m => m.Id == otherCustodian).Status = MembershipStatus.Active);
        await Send(client, reviewer, AdminPath + "/approve", new { binding = beta.Binding, requestId = betaRequest.Id }, 204, other);
        var active = await Read(custodian, other);
        Assert.Equal("Active", active.Status);
        Assert.Equal("ApprovedPortal", active.Mode);
        Assert.Equal(2, active.Revision);
        Assert.False(active.CanRequest);
        await Send(client, reviewer, AdminPath + "/request", new { binding = active.Binding }, 409, other);
        // Simulate pre-upgrade history, including a timed-out request and a still-live early request.
        async Task<Guid> LegacyRequest(int hours)
        {
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO gccs.evidence_policy_actions(id,tenant_id,membership_id,actor_id,policy_sequence,action,occurred_at,expires_at)
                SELECT {id},{other},{otherCustodian},{custodian},max(sequence),'Requested',
                    now()-{hours} * interval '1 hour',now()+interval '60 days'
                FROM gccs.external_reference_policies WHERE tenant_id={other}
                """);
            return id;
        }
        var oldId = await LegacyRequest(25);
        Assert.Null((await Read(reviewer, other)).Pending);
        await Send(client, reviewer, AdminPath + "/approve", new { binding = active.Binding, requestId = oldId }, 409, other);
        var early = new { binding = active.Binding, requestId = await LegacyRequest(1) };
        Assert.False((await Read(reviewer, other)).CanApprove);
        await Send(client, reviewer, AdminPath + "/approve", early, 409, other);
        Assert.False(await db.Database.SqlQuery<bool>($"""
            SELECT gccs.apply_evidence_policy_action({other},{reviewer},max(sequence),'Approved',{early.requestId}) AS "Value"
            FROM gccs.external_reference_policies WHERE tenant_id={other}
            """).SingleAsync());
        await Send(client, custodian, AdminPath + "/withdraw", early, 204, other);
        Assert.Null((await Read(reviewer, other)).Pending);
        Assert.False((await Read(custodian, other)).CanRequest);
        Assert.False(await db.Database.SqlQuery<bool>($"""
            SELECT gccs.apply_evidence_policy_action({other},{custodian},max(sequence),'Requested',NULL) AS "Value"
            FROM gccs.external_reference_policies WHERE tenant_id={other}
            """).SingleAsync());
        await LegacyRequest(0);
        await Race(reviewer, "/suspend", new { binding = renewed.Binding });
        Assert.Equal("Suspended", (await Read(reviewer)).Status);
        await Send(client, reviewer, AdminPath + "/request", new { binding = renewed.Binding }, 409);
        await Send(client, reviewer, Collection, null, 404);
        Assert.Equal(active.Binding, (await Read(reviewer, other)).Binding);
        Assert.Equal(5, await db.AuditLogEntries.CountAsync(e => e.TenantId == tenant && e.EntityType == "EvidencePolicy"));
        Assert.Equal(3, await db.AuditLogEntries.CountAsync(e => e.TenantId == other && e.EntityType == "EvidencePolicy"));
        var pendingBeta = (await Read(custodian, other)).Pending!;
        await db.Database.ExecuteSqlRawAsync("INSERT INTO gccs.external_reference_policies(payload) VALUES ('Disabled')");
        await Send(client, custodian, AdminPath + "/approve", new { binding = active.Binding, requestId = pendingBeta.Id }, 404, other);
        await Send(client, reviewer, AdminPath, null, 404, other);
    }

    private async Task SeedPolicy(GccsDbContext db, Guid owner, Guid parent, bool portal, DateTime? expiresAt = null)
    {
        var fields = new Dictionary<string, object>
        {
            ["tenantId"] = owner, ["contractClauseId"] = parent, ["obligationId"] = obligation,
            ["enabled"] = true, ["revision"] = 1, ["mode"] = portal ? "ApprovedPortal" : "ManualLookup",
            ["approvalId"] = "original", ["manualTransferApproved"] = true,
            ["noticeVersion"] = NoCuiNotice.CurrentVersion, ["expiresAt"] = expiresAt ?? DateTime.UtcNow.AddDays(portal ? -1 : 2)
        };
        if (portal)
        {
            fields["origin"] = new Uri(Portal).GetLeftPart(UriPartial.Authority);
            fields["approvedHost"] = new Uri(Portal).Host;
            fields["page"] = fields["approvedPage"] = new Uri(Portal).AbsolutePath;
        }
        else fields["procedureId"] = "local";
        var payload = JsonSerializer.Serialize(fields);
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO gccs.external_reference_policies(tenant_id,payload) VALUES ({owner},{payload})");
    }

    private WebApplicationFactory<Program> Factory(bool postgres = false, string? administrationDatabase = null, Action<IServiceCollection>? configure = null)
    {
        policy.ManualTenantId = other;
        var factory = app.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LocalDependencies:Enabled", "false");
            builder.UseSetting("ConnectionStrings:GccsDatabase", string.Empty);
            builder.UseSetting("Security:MembershipAuthorization:Enforce", "true");
            builder.ConfigureServices(services =>
            {
                services.AddDbContext<GccsDbContext>(options =>
                {
                    if (postgres) options.UseGccsPostgres(administrationDatabase ?? Environment.GetEnvironmentVariable("GCCS_TEST_POSTGRES_CONNECTION")!);
                    else options.UseInMemoryDatabase(tenant.ToString());
                });
                services.AddScoped<ExternalReferenceService>();
                services.AddSingleton<ILoggerProvider>(logs);
                services.AddScoped<IExternalReferenceRepository, EfExternalReferenceRepository>();
                if (administrationDatabase == null) services.AddSingleton<IExternalReferencePolicy>(policy);
                else
                {
                    services.AddScoped<IExternalReferencePolicy, ExternalReferencePolicyReader>();
                    services.AddScoped<IEvidenceAdministrationStore, EfEvidenceAdministrationStore>();
                    services.AddScoped<EvidenceAdministration>();
                }
                services.AddScoped<ITenantMembershipRepository, EfTenantMembershipRepository>();
                services.AddScoped<ITenantRepository, EfTenantRepository>();
                services.AddScoped<INoCuiAcknowledgementRepository, EfNoCuiAcknowledgementRepository>();
                services.AddScoped<IDataHandlingNoticeAcknowledgementRepository, EfDataHandlingNoticeAcknowledgementRepository>();
                configure?.Invoke(services);
                services.AddScoped<EfAuditEventWriter>();
                services.AddScoped<IAuditEventWriter>(s => new TestWriter(s.GetRequiredService<EfAuditEventWriter>(), fault));
            });
        });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        if (postgres) ExternalReferencePostgresTests.InstallAsync(db).GetAwaiter().GetResult();
        Seed(db);
        db.SaveChanges();
        return factory;
    }

    private void Seed(GccsDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var id in new[] { tenant, other })
            db.Tenants.Add(new TenantEntity { Id = id, Name = $"Fixture {id:N}", Status = TenantStatus.Active,
                DataPosture = TenantDataPosture.NoCui, CreatedAt = now });
        foreach (var (user, member) in new[] { (custodian, custodianId), (reviewer, reviewerId), (replacement, replacementId) })
        {
            db.Users.Add(new UserEntity { Id = user, TenantId = tenant, Status = UserStatus.Active,
                DisplayName = user == custodian ? "Synthetic requester" : "Synthetic approver", Email = $"{user:N}@example.invalid", CreatedAt = now });
            db.TenantMemberships.Add(new TenantMembershipEntity { Id = member, TenantId = tenant, UserId = user,
                Status = MembershipStatus.Active, RoleName = RoleCatalog.Owner, CreatedAt = now });
            db.NoCuiAcknowledgements.Add(new NoCuiAcknowledgementEntity { Id = Guid.NewGuid(), UserId = user, TenantId = tenant,
                NoticeCopy = NoCuiNotice.Copy, NoticeVersion = NoCuiNotice.CurrentVersion, AcknowledgedAt = now, CreatedAt = now });
        }
        foreach (var (user, member) in new[] { (custodian, otherCustodian), (reviewer, otherReviewer) })
        {
            db.TenantMemberships.Add(new TenantMembershipEntity { Id = member, TenantId = other, UserId = user,
                Status = MembershipStatus.Active, RoleName = RoleCatalog.Owner, CreatedAt = now });
            db.NoCuiAcknowledgements.Add(new NoCuiAcknowledgementEntity { Id = Guid.NewGuid(), UserId = user, TenantId = other,
                NoticeCopy = NoCuiNotice.Copy, NoticeVersion = NoCuiNotice.CurrentVersion, AcknowledgedAt = now, CreatedAt = now });
        }
        NoticeTestData.Seed(db);
        db.Obligations.Add(new ObligationEntity { Id = obligation, Title = "Synthetic obligation", ReviewState = ReviewState.Published });
        foreach (var id in new[] { clause, second, otherClause })
        {
            var contract = Guid.NewGuid();
            db.Contracts.Add(new ContractEntity { Id = contract, TenantId = id == otherClause ? other : tenant, ContractNumber = $"S-{id:N}",
                Title = "Synthetic contract", DataHandlingPosture = DataHandlingPosture.NoFciOrCui,
                Status = ContractStatus.Active, CreatedAt = now });
            db.Set<ContractClauseEntity>().Add(new ContractClauseEntity { Id = id, ContractId = contract,
                ClauseLibraryId = "synthetic", ReviewState = ReviewState.Published, CreatedAt = now });
            db.Set<ContractClauseObligationEntity>().Add(new ContractClauseObligationEntity { ContractClauseId = id, ObligationId = obligation });
        }
    }

    private sealed class TestPolicy : IExternalReferencePolicy
    {
        public EvidenceRequirement[]? Requirements;
        public bool Enabled = true;
        public Guid ManualTenantId;
        public bool PortalEnabled = true;
        public string CurrentBinding = Binding;
        public Task<ExternalReferencePolicy?> CurrentAsync(Guid tenantId, Guid clause, string obligation, CancellationToken ct)
        {
            var portal = PortalEnabled && tenantId != ManualTenantId;
            return Task.FromResult<ExternalReferencePolicy?>(Enabled
                ? new(portal ? "ApprovedPortal" : "ManualLookup", 1, tenantId == ManualTenantId ? Replacement : CurrentBinding,
                    portal ? Portal : null, DateTimeOffset.UtcNow.AddDays(1),
                    tenantId == ManualTenantId ? null : Requirements)
                : null);
        }
    }

    private sealed class AuditFault { public bool Enabled; }

    private sealed class LogCapture : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel level) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? error,
            Func<TState, Exception?, string> formatter) => Entries.Enqueue(formatter(state, error) + error);
        public void Dispose() { }
    }

    private sealed class TestWriter(EfAuditEventWriter writer, AuditFault fault) : IAuditEventWriter
    {
        public async Task WriteAsync(Guid tenantId, Guid actorUserId, AuditAction action, string entityType,
            string entityId, string summary, IReadOnlyDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default)
        {
            await writer.WriteAsync(tenantId, actorUserId, action, entityType, entityId, summary, metadata, cancellationToken);
            if (fault.Enabled) throw new AuditWriteException("Synthetic fault after flush.");
        }
    }
}
