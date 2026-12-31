using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gccs.Application.Audit;
using Gccs.Application.Reports;
using Gccs.Domain.Audit;
using Gccs.Domain.Companies;
using Gccs.Domain.Contracts;
using Gccs.Domain.Evidence;
using Gccs.Domain.Identity;
using Gccs.Domain.Reports;
using Gccs.Domain.Tenancy;
using Gccs.Domain.Vendors;
using Gccs.Infrastructure.Audit;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Gccs.Infrastructure.Reports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Gccs.Api.Tests;

public sealed class SubcontractorComplianceReportTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly WebApplicationFactory<Program> _factory;

    public SubcontractorComplianceReportTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TC_15_5_1_Generate_subcontractor_compliance_report_filtered_by_contract()
    {
        var ids = StoryIds.ForCase("tc-15-5-1");
        await using var factory = CreateFactory("tc-15-5-1", dbContext => SeedScenario(dbContext, ids));
        using var client = factory.CreateClient();

        var report = await GenerateReportAsync(client, ids.TenantId, ids.ContractId);

        Assert.Equal(ids.ContractId, report.Snapshot.ContractId);
        Assert.Equal(ReportArtifactLanguage.WorkflowGuidanceDisclaimer, report.Disclaimer);
        var row = Assert.Single(report.Snapshot.Rows);
        Assert.Equal(ids.SubcontractorId, row.SubcontractorId);
        Assert.Equal("Scoped Supplier LLC", row.Name);
        Assert.Equal("Level 1 in progress", row.CmmcStatus);
        Assert.Equal("Executed", row.NdaStatus);
    }

    [Fact]
    public async Task TC_15_5_2_Subcontractor_report_highlights_missing_and_overdue_evidence_requests()
    {
        var ids = StoryIds.ForCase("tc-15-5-2");
        await using var factory = CreateFactory("tc-15-5-2", dbContext => SeedScenario(dbContext, ids));
        using var client = factory.CreateClient();

        var report = await GenerateReportAsync(client, ids.TenantId, ids.ContractId);

        Assert.Equal(2, report.Snapshot.MissingEvidenceRequests);
        Assert.Equal(1, report.Snapshot.OverdueEvidenceRequests);
        var row = Assert.Single(report.Snapshot.Rows);
        Assert.True(row.HasMissingEvidence);
        Assert.True(row.HasOverdueEvidence);
        Assert.Contains(row.EvidenceRequests, request => request.Id == ids.OverdueRequestId && request.IsMissing && request.IsOverdue);
        Assert.Contains(row.EvidenceRequests, request => request.Id == ids.MissingRequestId && request.IsMissing && !request.IsOverdue);
        Assert.Contains(row.EvidenceRequests, request => request.Id == ids.SatisfiedRequestId && !request.IsMissing && !request.IsOverdue);
    }

    [Fact]
    public async Task TC_15_5_3_Subcontractor_report_includes_flow_down_statuses_by_subcontractor_and_contract()
    {
        var ids = StoryIds.ForCase("tc-15-5-3");
        await using var factory = CreateFactory("tc-15-5-3", dbContext => SeedScenario(dbContext, ids));
        using var client = factory.CreateClient();

        var report = await GenerateReportAsync(client, ids.TenantId, ids.ContractId);

        var row = Assert.Single(report.Snapshot.Rows);
        Assert.Contains(row.FlowDowns, flowDown => flowDown.Id == ids.SentFlowDownId && flowDown.Status == FlowDownStatus.Sent);
        Assert.Contains(row.FlowDowns, flowDown => flowDown.Id == ids.SignedFlowDownId && flowDown.Status == FlowDownStatus.Signed);
        Assert.Equal(1, report.Snapshot.OpenFlowDowns);
    }

    [Fact]
    public async Task TC_15_5_4_Subcontractor_report_export_is_tenant_scoped()
    {
        var ids = StoryIds.ForCase("tc-15-5-4");
        await using var factory = CreateFactory("tc-15-5-4", dbContext => SeedScenario(dbContext, ids));
        using var client = factory.CreateClient();

        var report = await GenerateReportAsync(client, ids.TenantId, ids.ContractId);

        Assert.Contains("Scoped Supplier LLC", report.ExportCsv, StringComparison.Ordinal);
        Assert.DoesNotContain("Other Contract Supplier", report.ExportCsv, StringComparison.Ordinal);
        Assert.DoesNotContain("Other Tenant Supplier", report.ExportCsv, StringComparison.Ordinal);
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        Assert.Contains(await dbContext.AuditLogEntries.Where(audit => audit.TenantId == ids.TenantId).ToArrayAsync(), audit =>
            audit.EntityType == "Report" &&
            audit.Action == AuditAction.Created &&
            audit.MetadataJson.Contains("SubcontractorCompliance", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("contract")]
    [InlineData("package-contract")]
    [InlineData("package-subcontractor")]
    [InlineData("empty")]
    [InlineData("null")]
    public async Task Invalid_report_scope_is_rejected_without_writes(string kind)
    {
        var ids = StoryIds.ForCase(kind);
        await using var factory = CreateFactory($"report-scope-{kind}", db => SeedScenario(db, ids));
        using var client = factory.CreateClient();
        foreach (var foreign in new[] { true, false })
        {
            var contractId = foreign ? ids.OtherTenantContractId : Guid.NewGuid();
            var supplierId = foreign ? ids.OtherTenantSubcontractorId : Guid.NewGuid();
            var path = kind == "contract"
                ? $"/api/reports/subcontractor-compliance?contractId={contractId}"
                : "/api/reports/evidence-packages";
            object? body = kind switch
            {
                "package-contract" => new { contractIds = new[] { ids.ContractId, contractId } },
                "package-subcontractor" => new { subcontractorIds = new[] { supplierId } },
                "empty" => new { controlIds = new[] { " " }, contractIds = new[] { Guid.Empty } },
                "null" => new { contractIds = (Guid[]?)null },
                _ => null
            };
            using var request = CreateRequest(HttpMethod.Post, path, body, ids.TenantId, Permission.ManageReports);
            using var response = await client.SendAsync(request);
            Assert.Equal(kind is "empty" or "null" ? HttpStatusCode.BadRequest : HttpStatusCode.NotFound, response.StatusCode);
        }
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        Assert.False(await db.Reports.AnyAsync());
        Assert.False(await db.AuditLogEntries.AnyAsync(x => x.EntityType == "Report"));
    }

    [Theory]
    [InlineData("", Permission.ViewReports)]
    [InlineData("/archive", Permission.ArchiveReports)]
    [InlineData("/restore", Permission.ArchiveReports)]
    [InlineData("/exports/pdf", Permission.ExportReports)]
    [InlineData("status", Permission.ExportReports)]
    [InlineData("content", Permission.ExportReports)]
    public async Task Sensitive_labor_snapshot_requires_current_permission(string suffix, Permission permission)
    {
        var ids = StoryIds.ForCase(suffix);
        var reportId = Guid.NewGuid();
        var exportId = Guid.NewGuid();
        var readExport = suffix is "status" or "content";
        var status = suffix == "/restore" ? ReportStatus.Archived : ReportStatus.Complete;
        await using var factory = CreateFactory($"sensitive-{reportId}", db =>
        {
            SeedScenario(db, ids);
            if (readExport)
                db.ReportExports.Add(new ReportExportEntity
                {
                    Id = exportId, TenantId = ids.TenantId, ReportId = reportId, Status = ReportExportStatus.Ready
                });
            db.Reports.Add(new ReportEntity
            {
                Id = reportId, TenantId = ids.TenantId, Type = ReportType.LaborCompliance, Status = status,
                SnapshotJson = """{"includesSensitiveEmployeeData":true,"assignments":[{"employeeName":"Synthetic Person"}]}"""
            });
        });
        using var client = factory.CreateClient();
        var path = readExport ? $"/api/report-exports/{exportId}" + (suffix == "content" ? "/content" : "")
            : $"/api/reports/{reportId}{suffix}";
        using var request = CreateRequest(suffix == "" || readExport ? HttpMethod.Get : HttpMethod.Post,
            path, new { reason = "Synthetic lifecycle test" }, ids.TenantId, permission);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("Synthetic Person", await response.Content.ReadAsStringAsync());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
        Assert.Equal(status, (await db.Reports.SingleAsync()).Status);
        Assert.Equal(readExport ? 1 : 0, await db.ReportExports.CountAsync());
        Assert.False(await db.AuditLogEntries.AnyAsync(x => x.EntityType == "Report" || x.EntityType == "ReportExport"));
        using var allowed = CreateRequest<object?>(HttpMethod.Get, $"/api/reports/{reportId}", null, ids.TenantId, Permission.ViewReports);
        allowed.Headers.Remove("X-Gccs-Dev-Permissions");
        allowed.Headers.Add("X-Gccs-Dev-Permissions", "ViewReports,ViewSensitiveEmployeeData");
        using var detail = await client.SendAsync(allowed);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Contains("Synthetic Person", await detail.Content.ReadAsStringAsync());
    }

    private static async Task<SubcontractorComplianceReportDto> GenerateReportAsync(HttpClient client, Guid tenantId, Guid contractId)
    {
        using var request = CreateRequest<object?>(HttpMethod.Post, $"/api/reports/subcontractor-compliance?contractId={contractId}", null, tenantId, Permission.ManageReports);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<SubcontractorComplianceReportDto>(JsonOptions) ??
            throw new InvalidOperationException("Expected subcontractor compliance report response.");
    }

    private WebApplicationFactory<Program> CreateFactory(string databaseName, Action<GccsDbContext>? seed = null) =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LocalDependencies:Enabled", "false");
            builder.UseSetting("ConnectionStrings:GccsDatabase", string.Empty);
            builder.ConfigureServices(services =>
            {
                services.AddAcknowledgedNoticeFixture();
                services.AddDbContext<GccsDbContext>(options => options.UseInMemoryDatabase(databaseName));
                services.AddScoped<IReportExportRepository, EfReportExportRepository>();
                services.AddScoped<SubcontractorComplianceReportService>();
                services.AddScoped<IReportRepository, EfReportRepository>();
                services.AddScoped<IAuditEventWriter, EfAuditEventWriter>();

                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<GccsDbContext>();
                dbContext.Database.EnsureDeleted();
                dbContext.Database.EnsureCreated();
                seed?.Invoke(dbContext);
                dbContext.SaveChanges();
            });
        });

    private static HttpRequestMessage CreateRequest<TContent>(
        HttpMethod method,
        string requestUri,
        TContent content,
        Guid tenantId,
        Permission permission)
    {
        var request = new HttpRequestMessage(method, requestUri);
        request.Headers.Add("X-Gccs-Dev-Auth", "true");
        request.Headers.Add("X-Gccs-Dev-Tenant", tenantId.ToString());
        request.Headers.Add("X-Gccs-Dev-User", Guid.NewGuid().ToString());
        request.Headers.Add("X-Gccs-Dev-Permissions", permission.ToString());
        if (content is not null)
        {
            request.Content = JsonContent.Create(content, options: JsonOptions);
        }

        return ClassifiedWorkflowTestData.Confirm(request);
    }

    private static void SeedScenario(GccsDbContext dbContext, StoryIds ids)
    {
        dbContext.Tenants.AddRange(CreateTenant(ids.TenantId), CreateTenant(ids.OtherTenantId));
        dbContext.Contracts.AddRange(
            CreateContract(ids.ContractId, ids.TenantId, "Scoped contract"),
            CreateContract(ids.OtherContractId, ids.TenantId, "Other contract"),
            CreateContract(ids.OtherTenantContractId, ids.OtherTenantId, "Other tenant contract"));
        dbContext.Subcontractors.AddRange(
            CreateSubcontractor(ids.SubcontractorId, ids.TenantId, "Scoped Supplier LLC"),
            CreateSubcontractor(ids.OtherContractSubcontractorId, ids.TenantId, "Other Contract Supplier"),
            CreateSubcontractor(ids.OtherTenantSubcontractorId, ids.OtherTenantId, "Other Tenant Supplier"));
        dbContext.Set<ContractSubcontractorEntity>().AddRange(
            new ContractSubcontractorEntity { ContractId = ids.ContractId, SubcontractorId = ids.SubcontractorId },
            new ContractSubcontractorEntity { ContractId = ids.OtherContractId, SubcontractorId = ids.OtherContractSubcontractorId },
            new ContractSubcontractorEntity { ContractId = ids.OtherTenantContractId, SubcontractorId = ids.OtherTenantSubcontractorId });
        dbContext.FlowDownClauses.AddRange(
            CreateFlowDown(ids.SentFlowDownId, ids.SubcontractorId, ids.ContractId, "52.204-21", FlowDownStatus.Sent),
            CreateFlowDown(ids.SignedFlowDownId, ids.SubcontractorId, ids.ContractId, "52.204-25", FlowDownStatus.Signed),
            CreateFlowDown(Guid.NewGuid(), ids.OtherContractSubcontractorId, ids.OtherContractId, "52.204-27", FlowDownStatus.Required),
            CreateFlowDown(Guid.NewGuid(), ids.OtherTenantSubcontractorId, ids.OtherTenantContractId, "52.222-41", FlowDownStatus.Required));
        dbContext.EvidenceItems.Add(new EvidenceItemEntity
        {
            Id = ids.ReceivedEvidenceId,
            TenantId = ids.TenantId,
            Name = "Received subcontractor evidence",
            Description = "Received.",
            Type = EvidenceType.SubcontractorCertification,
            OwnerFunction = "Contracts",
            Status = EvidenceStatus.Approved,
            CreatedAt = DateTimeOffset.UtcNow
        });
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        dbContext.SubcontractorEvidenceRequests.AddRange(
            new SubcontractorEvidenceRequestEntity
            {
                Id = ids.OverdueRequestId,
                TenantId = ids.TenantId,
                SubcontractorId = ids.SubcontractorId,
                RequestedItem = "Updated insurance certificate",
                RequestedEvidenceTypesJson = "[]",
                DueDate = today.AddDays(-7),
                Status = SubcontractorEvidenceRequestStatus.Sent,
                RelatedFlowDownClauseId = ids.SentFlowDownId,
                CreatedAt = DateTimeOffset.UtcNow
            },
            new SubcontractorEvidenceRequestEntity
            {
                Id = ids.MissingRequestId,
                TenantId = ids.TenantId,
                SubcontractorId = ids.SubcontractorId,
                RequestedItem = "Signed flow-down acknowledgement",
                RequestedEvidenceTypesJson = "[]",
                DueDate = today.AddDays(7),
                Status = SubcontractorEvidenceRequestStatus.Sent,
                RelatedFlowDownClauseId = ids.SentFlowDownId,
                CreatedAt = DateTimeOffset.UtcNow
            },
            new SubcontractorEvidenceRequestEntity
            {
                Id = ids.SatisfiedRequestId,
                TenantId = ids.TenantId,
                SubcontractorId = ids.SubcontractorId,
                RequestedItem = "CMMC status evidence",
                RequestedEvidenceTypesJson = "[]",
                DueDate = today.AddDays(-7),
                Status = SubcontractorEvidenceRequestStatus.Satisfied,
                RelatedFlowDownClauseId = ids.SignedFlowDownId,
                ReceivedEvidenceItemId = ids.ReceivedEvidenceId,
                CreatedAt = DateTimeOffset.UtcNow
            });
    }

    private static TenantEntity CreateTenant(Guid tenantId) =>
        new()
        {
            Id = tenantId,
            Name = "Subcontractor Report Tenant",
            Status = TenantStatus.Active,
            DataPosture = TenantDataPosture.NoCui,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static ContractEntity CreateContract(Guid contractId, Guid tenantId, string title) =>
        new()
        {
            Id = contractId,
            TenantId = tenantId,
            ContractNumber = contractId.ToString("N")[..8],
            Title = title,
            AgencyOrPrimeName = "Prime",
            Relationship = ContractorRelationship.Prime,
            Kind = ContractKind.FixedPrice,
            Status = ContractStatus.Active,
            PeriodOfPerformanceStart = new DateOnly(2026, 1, 1),
            PeriodOfPerformanceEnd = new DateOnly(2026, 12, 31),
            PlaceOfPerformance = "Remote",
            Description = title,
            DataHandlingPosture = DataHandlingPosture.FciOnly,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static SubcontractorEntity CreateSubcontractor(Guid subcontractorId, Guid tenantId, string name) =>
        new()
        {
            Id = subcontractorId,
            TenantId = tenantId,
            Name = name,
            Status = SubcontractorStatus.Active,
            RoleDescription = "Supplier readiness support",
            SmallBusinessStatus = "Small",
            CmmcStatus = "Level 1 in progress",
            InsuranceExpiresAt = new DateOnly(2026, 9, 30),
            NdaStatus = "Executed",
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static FlowDownClauseEntity CreateFlowDown(Guid id, Guid subcontractorId, Guid contractId, string clauseNumber, FlowDownStatus status) =>
        new()
        {
            Id = id,
            SubcontractorId = subcontractorId,
            ContractId = contractId,
            ClauseNumber = clauseNumber,
            Title = $"Flow-down {clauseNumber}",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private sealed record StoryIds(
        Guid TenantId,
        Guid OtherTenantId,
        Guid ContractId,
        Guid OtherContractId,
        Guid OtherTenantContractId,
        Guid SubcontractorId,
        Guid OtherContractSubcontractorId,
        Guid OtherTenantSubcontractorId,
        Guid SentFlowDownId,
        Guid SignedFlowDownId,
        Guid OverdueRequestId,
        Guid MissingRequestId,
        Guid SatisfiedRequestId,
        Guid ReceivedEvidenceId)
    {
        public static StoryIds ForCase(string caseName)
        {
            var suffix = Math.Abs(caseName.GetHashCode(StringComparison.Ordinal)) % 10000;
            return new StoryIds(
                Guid.Parse($"15515515-5155-1551-5515-51551551{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551552{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551553{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551554{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551555{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551556{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551557{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551558{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551559{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551560{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551561{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551562{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551563{suffix:D4}"),
                Guid.Parse($"15515515-5155-1551-5515-51551564{suffix:D4}"));
        }
    }
}
