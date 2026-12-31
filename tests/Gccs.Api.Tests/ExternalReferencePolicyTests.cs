using System.Text.Json;
using Gccs.Domain.Evidence;
using Gccs.Infrastructure.Evidence;
using Xunit;

namespace Gccs.Api.Tests;

public sealed class ExternalReferencePolicyTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Clause = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Host = "workspace.sharepoint.us";
    private const string Page = "/sites/Team/SitePages/Index.aspx";
    private static Dictionary<string, object?> Policy(bool portal = false)
    {
        Dictionary<string, object?> settings = new()
        {
            ["tenantId"] = Tenant, ["contractClauseId"] = Clause, ["obligationId"] = "O1",
            ["enabled"] = true, ["revision"] = 1, ["approvalId"] = "A1",
            ["manualTransferApproved"] = true, ["noticeVersion"] = "no-cui-mvp-v1",
            ["expiresAt"] = "2027-01-01T00:00:00Z", ["mode"] = portal ? "ApprovedPortal" : "ManualLookup"
        };
        if (portal)
        {
            settings["origin"] = "https://" + Host;
            settings["page"] = settings["approvedPage"] = Page;
            settings["approvedHost"] = Host;
        }
        else settings["procedureId"] = "Independent1";
        return settings;
    }

    private static Gccs.Application.Evidence.ExternalReferencePolicy? Parse(Dictionary<string, object?> values) =>
        ExternalReferencePolicyReader.Parse(JsonSerializer.Serialize(values, JsonSerializerOptions.Web), Tenant, Clause, "O1", 1, 2, Now);

    [Fact]
    public void Only_explicit_unique_approved_categories_with_bounded_counts_are_allowed()
    {
        foreach (var portal in new[] { false, true })
        {
            var values = Policy(portal);
            var prior = Parse(values)!;
            var rule = new EvidenceRequirement("Inspection", 1);
            values["requirements"] = new[] { rule };
            var parsed = Parse(values)!;
            Assert.NotEqual(prior.Binding, parsed.Binding);
            Assert.Equal(rule, Assert.Single(parsed.Requirements!));
            foreach (var invalid in new object?[] { null, Array.Empty<object>(), new object?[] { null },
                new[] { rule, rule }, new[] { rule with { Code = "untrusted" } },
                new[] { rule with { MinimumReviews = 0 } }, new[] { rule with { MinimumReviews = 11 } },
                new[] { new { code = "Inspection", minimumReviews = 1, notes = "untrusted" } } })
            {
                values["requirements"] = invalid;
                Assert.Null(Parse(values));
            }
        }
    }

    [Fact]
    public void ModesAreExclusiveAndBoundToConfiguration()
    {
        var manual = Policy();
        var original = Parse(manual)!;
        Assert.Null(original.PortalUrl);
        manual["procedureId"] = "Independent2";
        Assert.NotEqual(original.Binding, Parse(manual)!.Binding);
        manual["origin"] = null;
        Assert.Null(Parse(manual));
        manual["origin"] = "https://" + Host;
        Assert.Null(Parse(manual));
        var portal = Policy(true);
        Assert.Equal("https://" + Host + Page, Parse(portal)!.PortalUrl);
        portal["procedureId"] = "Independent1";
        Assert.Null(Parse(portal));
        var json = JsonSerializer.Serialize(Policy());
        Assert.Null(ExternalReferencePolicyReader.Parse(json.Insert(1, "\"enabled\":true,"), Tenant, Clause, "O1", 1, 2, Now));
        Assert.Null(ExternalReferencePolicyReader.Parse(json, Tenant, Clause, "O1", 2, 3, Now));
        Assert.Null(ExternalReferencePolicyReader.Parse(json, Guid.NewGuid(), Clause, "O1", 1, 2, Now));
        Assert.Null(ExternalReferencePolicyReader.Parse(json, Tenant, Guid.NewGuid(), "O1", 1, 2, Now));
        Assert.Null(ExternalReferencePolicyReader.Parse(json, Tenant, Clause, "O2", 1, 2, Now));
    }

    [Theory]
    [InlineData("enabled", false)]
    [InlineData("revision", 0)]
    [InlineData("manualTransferApproved", false)]
    [InlineData("noticeVersion", "obsolete")]
    [InlineData("approvalId", "unsafe/approval")]
    [InlineData("expiresAt", "2026-01-01T00:00:00Z")]
    [InlineData("expiresAt", "2028-01-01T00:00:00+01:00")]
    [InlineData("mode", "Unknown")]
    [InlineData("target", "ignored")]
    [InlineData("approvedHost", "different.sharepoint.us")]
    [InlineData("approvedPage", "/sites/Team/SitePages/Other.aspx")]
    [InlineData("origin", "http://workspace.sharepoint.us")]
    public void RejectsInvalidApprovals(string key, object value)
    {
        var data = Policy(true);
        data[key] = value;
        Assert.Null(Parse(data));
    }

    [Theory]
    [InlineData("*.sharepoint.us")]
    [InlineData("workspace.sharepoint.us.")]
    [InlineData("workspace.sharepoint.us:443")]
    [InlineData("user@example.invalid")]
    [InlineData("user@" + Host)]
    [InlineData("xn--alias.sharepoint.us")]
    [InlineData("wörkspace.sharepoint.us")]
    [InlineData("127.0.0.1")]
    [InlineData("workspace.sharepoint.us.example")]
    [InlineData("workspace.sharepoint.us\n")]
    [InlineData("workspace.sharepoint.com")]
    public void MatchingUnsafeOriginStillFails(string host)
    {
        var data = Policy(true);
        data["origin"] = "https://" + host;
        data["approvedHost"] = host;
        Assert.Null(Parse(data));
    }

    [Theory]
    [InlineData(Page + "?next=/")]
    [InlineData(Page + "#fragment")]
    [InlineData(Page + " ")]
    [InlineData("/sites/../SitePages/Index.aspx")]
    [InlineData("/sites/%2e/SitePages/Index.aspx")]
    [InlineData("/sites/X//SitePages/Index.aspx")]
    [InlineData("/sites/X/SitePages/{id}.aspx")]
    [InlineData("/sites/X/SitePages/Index.aspx\\")]
    [InlineData("/:x:/s/Team/Index.aspx")]
    public void MatchingUnsafePathStillFails(string page)
    {
        var data = Policy(true);
        data["page"] = data["approvedPage"] = page;
        Assert.Null(Parse(data));
    }

    [Fact]
    public void NoAutomaticReviewOrRevival()
    {
        var today = new DateOnly(2026, 1, 1);
        var pending = new ExternalReferenceLifecycle("PendingMapping", null);
        Assert.Null(pending.Transition("review", "Reviewed", today.AddDays(1), today));
        var confirmed = pending.Transition("confirm-mapping", null, null, today)!;
        Assert.Null(confirmed.Transition("review", "Reviewed", today, today));
        var failed = confirmed.Transition("review", "UnableToReview", null, today)!;
        Assert.True(failed.AllowsReview);
        var reviewed = failed.Transition("review", "Reviewed", today.AddDays(1), today)!;
        Assert.False(reviewed.AllowsReview);
        Assert.True(reviewed.Effective(false, today).RequiresMapping);
        var overdue = reviewed.Effective(true, today.AddDays(1));
        Assert.True(overdue.AllowsReview);
        var attention = overdue.Transition("review", "NeedsAttention", null, today.AddDays(1))!;
        Assert.True(attention.RequiresMapping);
        Assert.False(attention.AllowsReview);
        var retired = attention.Transition("retire", null, null, today)!;
        Assert.Equal(retired, retired.Effective(false, today));
        Assert.Null(retired.Transition("confirm-mapping", null, null, today));
    }
}
