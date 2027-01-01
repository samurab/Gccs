using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Gccs.Api.Security;
using Gccs.Application.Audit;
using Gccs.Application.Common;
using Gccs.Application.Identity;
using Gccs.Domain.Audit;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure.Audit;
using Gccs.Infrastructure.Common;
using Gccs.Infrastructure.Identity;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Gccs.Api.Tests;

public sealed class IdentityLinkTests
{
    private readonly IdentityLinkPlan plan = new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
    private readonly Guid membership = Guid.NewGuid();
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-2);
    private const string Email = "owner@example.invalid";

    [Fact]
    public void Deadline_replay_membership_and_configuration_are_bound_to_one_case()
    {
        var request = new LinkEvent(plan, membership, LinkStep.Requested, now);
        var proof = request with { Step = LinkStep.Confirmed };
        var approval = request with { Step = LinkStep.Approved };
        var deadline = now + IdentityLink.DecisionWindow;
        Assert.False(IdentityLink.CanAppend(plan, [request], LinkStep.Confirmed, deadline));
        Assert.True(IdentityLink.CanAppend(plan, [request, proof], LinkStep.Approved, deadline.AddTicks(-1)));
        Assert.False(IdentityLink.CanAppend(plan, [request, proof], LinkStep.Approved, deadline));
        Assert.True(IdentityLink.CanAppend(plan, [request], LinkStep.Revoked, deadline));
        Assert.False(IdentityLink.Active(plan, [request, proof, approval], now));
        Assert.False(IdentityLink.Active(plan, [request, proof, approval with { MembershipId = Guid.NewGuid() }], deadline));
        Assert.False(IdentityLink.Active(plan with { TenantId = Guid.NewGuid() }, [request, proof, approval], deadline));
        Assert.False(IdentityLink.Active(plan, [request, proof, approval with { At = deadline }], deadline.AddMinutes(1)));
        Assert.False(IdentityLink.CanAppend(plan with { ReviewerId = plan.OwnerId }, [], LinkStep.Requested, now));
    }

    private static void Configure(WebApplicationBuilder builder, IdentityLinkPlan p, int index = 0)
    {
        foreach (var field in typeof(IdentityLinkPlan).GetProperties().Where(f => f.PropertyType == typeof(Guid)))
            builder.Configuration[$"Authentication:IdentityLinks:{index}:{field.Name}"] = field.GetValue(p)!.ToString();
        builder.Configuration["Authentication:Customer:Authority"] = "https://customer.invalid";
        builder.Configuration["Authentication:Customer:Audience"] = "customer";
        builder.Configuration["Authentication:Workforce:Authority"] = "https://workforce.invalid";
        builder.Configuration["Authentication:Workforce:Audience"] = "workforce";
        builder.Configuration["Security:MembershipAuthorization:Enforce"] = "true";
        builder.Configuration["Security:DevelopmentAuth:Enabled"] = "false";
    }

    [Fact]
    public async Task Disabled_by_default_and_ambiguous_configuration_rejected()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddIdentityLinks(builder.Configuration, false, builder.Environment);
        await using var app = builder.Build();
        app.MapIdentityLinks();
        Assert.Null(app.Services.GetService<IdentityLinkService>());
        var invalid = WebApplication.CreateBuilder();
        Configure(invalid, plan);
        Assert.Throws<InvalidOperationException>(() => invalid.Services.AddIdentityLinks(invalid.Configuration, true, invalid.Environment));
        Configure(invalid, plan with { CaseId = Guid.NewGuid() }, 1);
        Assert.Throws<InvalidOperationException>(() => invalid.Services.AddIdentityLinks(invalid.Configuration, false, invalid.Environment));
    }

    [Fact]
    public void Malformed_recovery_case_cannot_be_silently_skipped()
    {
        var builder = WebApplication.CreateBuilder();
        Configure(builder, plan);
        builder.Configuration["Authentication:IdentityLinks:0:OwnerId"] = "invalid";
        Assert.Throws<InvalidOperationException>(() =>
            builder.Services.AddIdentityLinks(builder.Configuration, false, builder.Environment));
    }

    [Fact]
    public void Recovery_tokens_cannot_use_clock_skew_at_either_boundary()
    {
        var actor = new LinkActor(plan.CustomerDirectoryId, plan.CustomerId, Email, false,
            now.AddMinutes(-1), now.AddMinutes(1), now);
        Assert.False(actor.ValidAt(now.AddTicks(-1)));
        Assert.True(actor.ValidAt(now));
        Assert.False(actor.ValidAt(actor.Expires));
    }

    private readonly SymmetricSecurityKey key = new(RandomNumberGenerator.GetBytes(32)) { KeyId = "test" };

    private string Token(Guid subject, bool customer = false, bool reviewer = false, string? email = Email,
        Guid? directory = null, int age = 0, string? scope = null, bool expired = false)
    {
        var plane = customer ? "customer" : "workforce";
        var claims = new Dictionary<string, object>
        {
            ["oid"] = subject.ToString(),
            ["tid"] = (directory ?? (customer ? plan.CustomerDirectoryId : plan.WorkforceDirectoryId)).ToString(),
            ["scp"] = scope ?? (customer ? "access_as_customer" : "access_as_user")
        };
        if (reviewer) claims["roles"] = PlatformAuthorization.PlatformOperatorRole;
        if (email != null) claims["email"] = email;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = $"https://{plane}.invalid", Audience = plane, Claims = claims,
            IssuedAt = DateTime.UtcNow.AddMinutes(-age), NotBefore = DateTime.UtcNow.AddHours(-1),
            Expires = expired ? now.AddSeconds(-10).UtcDateTime : DateTime.UtcNow.AddHours(1), SigningCredentials = new(key, SecurityAlgorithms.HmacSha256)
        });
    }

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FailAudit : IAuditEventWriter
    {
        public Task WriteAsync(Guid tenantId, Guid actorUserId, AuditAction action, string entityType,
            string entityId, string summary, IReadOnlyDictionary<string, string>? metadata = null,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Synthetic audit failure");
    }

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public Task Signed_tokens_require_both_identities_and_independent_review_then_recheck_every_request() =>
        RunCaseAsync(addSecondMembership: false);

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public Task Another_membership_blocks_resolution_but_allows_owner_revocation() =>
        RunCaseAsync(addSecondMembership: true);

    private async Task RunCaseAsync(bool addSecondMembership)
    {
        var connection = await PostgresTestDatabase.CreateIsolatedAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        Configure(builder, plan);
        var services = builder.Services;
        var clock = new Clock(now);
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<GccsDbContext>(o => o.UseGccsPostgres(connection));
        services.AddScoped<IApplicationTransaction, EfApplicationTransaction>();
        services.AddScoped<ITenantMembershipRepository, EfTenantMembershipRepository>();
        services.AddScoped<IAuditEventWriter, EfAuditEventWriter>();
        services.AddScoped<ITenantWorkspaceSelectionRepository, EfTenantWorkspaceSelectionRepository>();
        services.AddScoped<TenantWorkspaceSelectionService>();
        services.AddScoped<IIdentityLinkStore, EfIdentityLinkStore>();
        services.AddGccsApiSecurity(builder.Configuration, builder.Environment);
        foreach (var plane in new[] { "customer", "workforce" })
        {
            var scheme = plane == "customer" ? ApiSecurityExtensions.CustomerJwtAuthenticationScheme
                : ApiSecurityExtensions.WorkforceJwtAuthenticationScheme;
            services.PostConfigure<JwtBearerOptions>(scheme, o => o.ConfigurationManager =
                new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
                {
                    Issuer = $"https://{plane}.invalid", SigningKeys = { key }
                }));
        }
        await using var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseGccsTenantMembershipAuthorization(builder.Configuration, builder.Environment);
        app.UseAuthorization();
        app.MapIdentityLinks();
        app.MapGet("/api/me/tenants", (ClaimsPrincipal user, TenantWorkspaceSelectionService service) =>
            service.ListAsync(Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!)))
            .RequireAuthorization().AllowWithoutTenantMembership();
        app.MapPost("/api/invitations/{token}/accept", () => Results.NoContent())
            .RequireAuthorization().AllowWithoutTenantMembership();
        app.MapGet("/api/probe", (ClaimsPrincipal principal) => Results.Text(
            $"{principal.FindFirstValue(ClaimTypes.NameIdentifier)}/{principal.FindFirstValue("oid")}/{principal.FindFirstValue(ApiSecurityExtensions.RoleNameClaimType)}"))
            .RequireAuthorization();
        await using var fixture = app.Services.CreateAsyncScope();
        var db = fixture.ServiceProvider.GetRequiredService<GccsDbContext>();
        await db.Database.MigrateAsync();
        db.Tenants.Add(new TenantEntity { Id = plan.TenantId, Name = "Synthetic", Status = TenantStatus.Active,
            DataPosture = TenantDataPosture.NoCui, CreatedAt = now });
        db.Users.Add(new UserEntity { Id = plan.OwnerId, TenantId = plan.TenantId, Email = Email,
            DisplayName = "Synthetic Owner", Status = UserStatus.Active, CreatedAt = now });
        db.TenantMemberships.Add(new TenantMembershipEntity { Id = membership, UserId = plan.OwnerId,
            TenantId = plan.TenantId, RoleName = RoleCatalog.Owner, Status = MembershipStatus.Active, CreatedAt = now });
        await db.SaveChangesAsync();
        var store = fixture.ServiceProvider.GetRequiredService<IIdentityLinkStore>();
        // EF alone creates the table. No case is eligible until the guard verifies journal protection.
        Assert.Null(await store.EligibleMembershipAsync(plan, Email, default));
        await MigrationDriftGuard.MigrateAsync(db);
        Assert.Equal(membership, await store.EligibleMembershipAsync(plan, Email, default));
        var failing = new IdentityLinkService(new EfIdentityLinkStore(db, new FailAudit()),
            fixture.ServiceProvider.GetRequiredService<IApplicationTransaction>(), clock);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.ChangeAsync(plan,
            new(plan.WorkforceDirectoryId, plan.OwnerId, Email, false, now, now.AddMinutes(5), now), LinkStep.Requested, default));
        Assert.Equal("Synthetic audit failure", failure.Message);
        Assert.Empty(await store.HistoryAsync(plan, default));
        var otherUserId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        db.Tenants.Add(new TenantEntity { Id = otherTenantId, Name = "Unrelated synthetic", Status = TenantStatus.Active,
            DataPosture = TenantDataPosture.NoCui, CreatedAt = now });
        db.Users.Add(new UserEntity { Id = otherUserId, TenantId = otherTenantId, Email = "other@example.invalid",
            DisplayName = "Existing user", Status = UserStatus.Active, CreatedAt = now });
        await db.SaveChangesAsync();
        Assert.Null(await store.EligibleMembershipAsync(plan with { CustomerId = otherUserId }, Email, default));
        Assert.Null(await store.EligibleMembershipAsync(plan with { TenantId = otherTenantId }, Email, default));
        await app.StartAsync();
        using var client = app.GetTestClient();

        async Task<HttpStatusCode> Send(string operation, string token, Guid? tenant = null)
        {
            var probe = operation == "probe";
            var path = probe ? "/api/probe" : operation == "confirm" ? "/api/me/identity-links/confirm"
                : $"/api/platform/identity-links/{operation}";
            using var request = new HttpRequestMessage(probe ? HttpMethod.Get : HttpMethod.Post, path);
            request.Headers.Authorization = new("Bearer", token);
            request.Headers.Add(ApiSecurityExtensions.TenantSelectionHeader, (tenant ?? plan.TenantId).ToString());
            if (!probe) request.Content = JsonContent.Create(new { plan.CaseId });
            using var response = await client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.OK && probe)
                Assert.Equal($"{plan.OwnerId}/{plan.CustomerId}/{RoleCatalog.Owner}", await response.Content.ReadAsStringAsync());
            return response.StatusCode;
        }

        var owner = Token(plan.OwnerId, age: 3);
        var reviewer = Token(plan.ReviewerId, reviewer: true, email: "operator@example.invalid", age: 3);
        var customer = Token(plan.CustomerId, true, age: 3);
        var events = db.AuditLogEntries.AsNoTracking().Where(a => a.TenantId == plan.TenantId);
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", customer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", reviewer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", Token(plan.OwnerId, age: 20)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", owner, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", customer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", Token(plan.OwnerId, age: 3, expired: true)));
        Assert.False(await events.AnyAsync());
        var race = await Task.WhenAll(Send("request", owner), Send("request", owner));
        Assert.Contains(HttpStatusCode.NoContent, race);
        Assert.Contains(HttpStatusCode.NotFound, race);
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("confirm", owner));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("confirm", Token(plan.CustomerId, true, directory: Guid.NewGuid(), age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(Guid.NewGuid(), true, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(plan.CustomerId, true, email: null, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(plan.CustomerId, true, email: "other@example.invalid", age: 3)));
        Assert.Equal(HttpStatusCode.NoContent, await Send("confirm", customer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(plan.OwnerId, reviewer: true, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(plan.ReviewerId, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(Guid.NewGuid(), reviewer: true, age: 3)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", customer));
        Assert.Equal(HttpStatusCode.NoContent, await Send("approve", reviewer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
        clock.Now = DateTimeOffset.UtcNow.AddMinutes(1);
        var fresh = Token(plan.CustomerId, true);
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", customer));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", Token(plan.OwnerId, true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", Token(plan.CustomerId, true, scope: "wrong")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", fresh, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Forbidden, await Send("probe", Token(Guid.NewGuid(), true)));
        Assert.Equal(HttpStatusCode.OK, await Send("probe", fresh));
        using (var list = new HttpRequestMessage(HttpMethod.Get, "/api/me/tenants"))
        {
            list.Headers.Authorization = new("Bearer", fresh);
            using var response = await client.SendAsync(list);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var workspaces = await response.Content.ReadFromJsonAsync<TenantWorkspaceListDto>();
            Assert.Equal(plan.TenantId, Assert.Single(workspaces!.Tenants).TenantId);
        }
        using (var invite = new HttpRequestMessage(HttpMethod.Post, "/api/invitations/synthetic/accept"))
        {
            invite.Headers.Authorization = new("Bearer", fresh);
            using var response = await client.SendAsync(invite);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        Assert.Null(await store.EligibleMembershipAsync(plan with { CaseId = Guid.NewGuid() }, Email, default));
        Assert.Equal(3, (await store.HistoryAsync(plan, default)).Count);
        Assert.Equal(3, await events.CountAsync());
        if (addSecondMembership)
        {
            // Only change synthetic fixtures. A second membership must close access to both workspaces.
            var other = Guid.NewGuid();
            db.Tenants.Add(new TenantEntity { Id = other, Name = "Other synthetic", Status = TenantStatus.Active,
                DataPosture = TenantDataPosture.NoCui, CreatedAt = now });
            db.TenantMemberships.Add(new TenantMembershipEntity { Id = Guid.NewGuid(), UserId = plan.OwnerId,
                TenantId = other, RoleName = RoleCatalog.Owner, Status = MembershipStatus.Active, CreatedAt = now });
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", fresh));
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", fresh, other));
        }
        Assert.Equal(HttpStatusCode.NotFound, await Send("revoke", Token(Guid.NewGuid(), reviewer: true)));
        Assert.Equal(HttpStatusCode.NoContent, await Send("revoke", addSecondMembership ? owner : reviewer));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", fresh));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", owner));
        // Replaying startup against a populated schema must not revive a revoked case.
        var journal = (await store.HistoryAsync(plan, default)).ToArray();
        var audit = await events.OrderBy(a => a.Id).Select(a => new { a.Id, a.ActorUserId, a.OccurredAt }).ToArrayAsync();
        var history = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Contains("20270101050000_AddIdentityLinkEvents", history);
        await MigrationDriftGuard.MigrateAsync(db);
        Assert.Equal(history, (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.Equal(journal, (await store.HistoryAsync(plan, default)).ToArray());
        Assert.Equal(audit, await events.OrderBy(a => a.Id)
            .Select(a => new { a.Id, a.ActorUserId, a.OccurredAt }).ToArrayAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", fresh));
        Assert.Equal(4, journal.Length);
        Assert.Equal(4, await events.CountAsync());
        Assert.Equal(1, await events.CountAsync(e => e.ActorUserId == plan.CustomerId));
        Assert.Equal(addSecondMembership ? 1 : 2, await events.CountAsync(e => e.ActorUserId == plan.ReviewerId));
        Assert.Equal(addSecondMembership ? 2 : 1, await events.CountAsync(e => e.ActorUserId == plan.OwnerId));
        Assert.Equal(plan.OwnerId, (await db.Users.AsNoTracking().SingleAsync(u => u.TenantId == plan.TenantId)).Id);
        Assert.Equal(RoleCatalog.Owner, (await db.TenantMemberships.AsNoTracking().SingleAsync(m => m.Id == membership)).RoleName);
    }
}
