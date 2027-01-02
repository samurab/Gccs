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
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
        if (p.OriginalEmail != null)
            builder.Configuration[$"Authentication:IdentityLinks:{index}:OriginalEmail"] = p.OriginalEmail;
        if (p.ReplacementEmail != null)
            builder.Configuration[$"Authentication:IdentityLinks:{index}:ReplacementEmail"] = p.ReplacementEmail;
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
        Guid? directory = null, int age = 0, string? scope = null, bool expired = false, string? alias = null, bool mfa = false)
    {
        var plane = customer ? "customer" : "workforce";
        var claims = new Dictionary<string, object>
        {
            ["oid"] = subject.ToString(),
            ["tid"] = (directory ?? (customer ? plan.CustomerDirectoryId : plan.WorkforceDirectoryId)).ToString(),
            ["scp"] = scope ?? (customer ? "access_as_customer" : "access_as_user")
        };
        if (mfa) claims["amr"] = new[] { "mfa" };
        if (reviewer) claims["roles"] = PlatformAuthorization.PlatformOperatorRole;
        if (email != null) claims["email"] = email;
        if (alias != null) claims["emails"] = alias;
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

    private void SeedOwner(GccsDbContext db, IdentityLinkPlan plan)
    {
        db.Tenants.Add(new TenantEntity { Id = plan.TenantId, Name = "Synthetic", Status = TenantStatus.Active,
            DataPosture = TenantDataPosture.NoCui, CreatedAt = now });
        db.Users.Add(new UserEntity { Id = plan.OwnerId, TenantId = plan.TenantId, Email = Email,
            DisplayName = "Synthetic Owner", Status = UserStatus.Active, CreatedAt = now });
        db.TenantMemberships.Add(new TenantMembershipEntity { Id = membership, UserId = plan.OwnerId,
            TenantId = plan.TenantId, RoleName = RoleCatalog.Owner, Status = MembershipStatus.Active, CreatedAt = now });
    }

    private const string Target = "replacement@example.invalid";

    [Fact]
    public void Nested_address_settings_cannot_fall_back_to_ordinary_recovery()
    {
        var builder = WebApplication.CreateBuilder();
        Configure(builder, plan);
        builder.Configuration["Authentication:IdentityLinks:0:OriginalEmail:0"] = Email;
        builder.Configuration["Authentication:IdentityLinks:0:ReplacementEmail:0"] = Target;
        Assert.Throws<InvalidOperationException>(() =>
            builder.Services.AddIdentityLinks(builder.Configuration, false, builder.Environment));
    }

    [Theory]
    [InlineData(null, Target)]
    [InlineData(Email, null)]
    [InlineData(Email, Email)]
    [InlineData(Email, "bad")]
    [InlineData(Email, "new@example.invalid ")]
    [InlineData(Email, "new@example.invalid\nother@example.invalid")]
    public void Invalid_email_migration_configuration_is_rejected(string? source, string? target)
    {
        var builder = WebApplication.CreateBuilder();
        Configure(builder, plan with { OriginalEmail = source, ReplacementEmail = target });
        Assert.Throws<InvalidOperationException>(() =>
            builder.Services.AddIdentityLinks(builder.Configuration, false, builder.Environment));
    }

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public Task Migrating_email_is_atomic_and_retains_original_owner_and_history() =>
        RunCaseAsync(addSecondMembership: false, migrate: true);

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public async Task Upgrade_preserves_prior_decisions_and_cannot_convert_an_existing_request()
    {
        var options = new DbContextOptionsBuilder<GccsDbContext>()
            .UseGccsPostgres(await PostgresTestDatabase.CreateIsolatedAsync()).Options;
        await using var db = new GccsDbContext(options);
        await db.GetService<IMigrator>().MigrateAsync("20270101050000_AddIdentityLinkEvents");
        var before = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        SeedOwner(db, plan);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO gccs.identity_link_events
              (case_id, tenant_id, membership_id, workforce_directory_id, owner_id, customer_directory_id,
               customer_id, reviewer_id, step, actor_id, occurred_at)
            VALUES ({plan.CaseId}, {plan.TenantId}, {membership}, {plan.WorkforceDirectoryId}, {plan.OwnerId},
                    {plan.CustomerDirectoryId}, {plan.CustomerId}, {plan.ReviewerId}, 1, {plan.OwnerId}, {now})
            """);
        await MigrationDriftGuard.MigrateAsync(db);
        var after = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.Equal(before.Append("20270102040000_BindOwnerEmailMigration").Append("20270102210000_AddSingleOperatorRecovery"), after);
        var store = new EfIdentityLinkStore(db, new FailAudit());
        var history = await store.HistoryAsync(plan, default);
        var request = Assert.Single(history);
        Assert.Null(request.EmailBinding);
        Assert.Equal(membership, request.MembershipId);
        Assert.True(IdentityLink.CanAppend(plan, history, LinkStep.Confirmed, now));
        var changed = plan with { OriginalEmail = Email, ReplacementEmail = Target };
        Assert.False(IdentityLink.CanAppend(changed, await store.HistoryAsync(changed, default), LinkStep.Confirmed, now));
        Assert.Equal(Email, (await db.Users.AsNoTracking().SingleAsync()).Email);
    }

    [Fact]
    public void Single_operator_cannot_change_an_address_extend_a_window_or_reuse_a_decision()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var policy = new SingleOperatorPolicy(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
            "security@example.invalid", Email, now, now.AddMinutes(15));
        var single = plan with { ReviewerId = plan.OwnerId, SingleOperator = policy };
        Assert.True(single.Valid);
        Assert.False((single with { OriginalEmail = Email, ReplacementEmail = Target }).Valid);
        Assert.False((single with { ReviewerId = plan.ReviewerId }).Valid);
        Assert.False((policy with { AlertEmail = Email }).Valid);
        Assert.False((policy with { PublicKey = new string('?', 124) }).Valid);
        Assert.False((policy with { EndsAt = now.AddMinutes(31) }).Valid);
        Assert.False(IdentityLink.CanAppend(single, [], LinkStep.Requested, now.AddTicks(-1)));
        Assert.False(IdentityLink.CanAppend(single, [], LinkStep.Requested, policy.EndsAt));
        var request = new LinkEvent(single, membership, LinkStep.Requested, now, null, policy.Binding);
        var confirmation = request with { Step = LinkStep.Confirmed, Nonce = new string('A', 64) };
        var changed = single with { SingleOperator = policy with { EndsAt = now.AddMinutes(20) } };
        Assert.False(IdentityLink.CanAppend(changed, [request, confirmation], LinkStep.Approved, now));
        Assert.False(IdentityLink.CanAppend(single, [request, confirmation], LinkStep.Approved, policy.EndsAt));
        Assert.True(IdentityLink.CanAppend(single, [request, confirmation], LinkStep.Revoked, policy.EndsAt));
        var proof = Convert.ToBase64String(key.SignData(System.Text.Encoding.UTF8.GetBytes(
            policy.Challenge(confirmation)), HashAlgorithmName.SHA256));
        Assert.True(policy.Verify(confirmation, proof));
        Assert.False(policy.Verify(confirmation with { MembershipId = Guid.NewGuid() }, proof));
        Assert.False(policy.Verify(confirmation with { Plan = single with { TenantId = Guid.NewGuid() } }, proof));
        Assert.False(policy.Verify(confirmation with { Nonce = new string('B', 64) }, proof));
        Assert.False(policy.Verify(confirmation, new string('?', 88)));
    }

    private sealed class NoticeSender : IRecoveryNoticeSender
    {
        public bool Fail { get; set; }
        public List<LinkStep> Sent { get; } = [];
        public Task SendAsync(string recipient, LinkStep step, CancellationToken ct)
        {
            Assert.Equal("security@example.invalid", recipient);
            if (Fail) throw new InvalidOperationException("Synthetic send failure");
            Sent.Add(step);
            return Task.CompletedTask;
        }
    }

    [PostgresFact]
    [Trait("Category", "PostgresIntegration")]
    public Task Single_operator_requires_mfa_fresh_customer_notice_and_case_bound_key() =>
        RunCaseAsync(false, solo: true);

    private async Task RunCaseAsync(bool addSecondMembership, bool migrate = false, bool solo = false)
    {
        var plan = migrate ? this.plan with { OriginalEmail = Email, ReplacementEmail = Target } : this.plan;
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (solo)
        {
            plan = plan with { ReviewerId = plan.OwnerId, SingleOperator = new(
                Convert.ToBase64String(signingKey.ExportSubjectPublicKeyInfo()), "security@example.invalid", Email,
                now.AddMinutes(-2), now.AddMinutes(20)) };
        }
        var customerEmail = plan.ReplacementEmail ?? Email;
        var connection = await PostgresTestDatabase.CreateIsolatedAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        Configure(builder, plan);
        if (plan.SingleOperator is { } policy)
        {
            const string prefix = "Authentication:IdentityLinks:0:SingleOperator:";
            builder.Configuration[prefix + "PublicKey"] = policy.PublicKey;
            builder.Configuration[prefix + "AlertEmail"] = policy.AlertEmail;
            builder.Configuration[prefix + "OwnerEmail"] = policy.OwnerEmail;
            builder.Configuration[prefix + "StartsAt"] = policy.StartsAt.ToString("O");
            builder.Configuration[prefix + "EndsAt"] = policy.EndsAt.ToString("O");
            builder.Configuration["InvitationDelivery:Enabled"] = "true";
            Assert.Throws<InvalidOperationException>(() =>
                builder.Services.AddIdentityLinks(builder.Configuration, false, builder.Environment));
            builder.Configuration["Security:SingleOperatorRecovery:Enabled"] = "true";
        }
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
        var notices = new NoticeSender();
        services.AddSingleton<IRecoveryNoticeSender>(notices);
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
        SeedOwner(db, plan);
        await db.SaveChangesAsync();
        var roleId = Guid.NewGuid();
        var previousAuditId = Guid.NewGuid();
        if (migrate)
        {
            db.Roles.Add(new RoleEntity { Id = roleId, TenantId = plan.TenantId,
                Name = RoleCatalog.Owner, CreatedAt = now });
            db.Set<UserRoleEntity>().Add(new UserRoleEntity { UserId = plan.OwnerId, RoleId = roleId });
            foreach (var permission in RoleCatalog.GetPermissions(RoleCatalog.Owner))
                db.Set<RolePermissionEntity>().Add(new RolePermissionEntity { RoleId = roleId, Permission = permission });
            db.AuditLogEntries.Add(new AuditLogEntryEntity { Id = previousAuditId, TenantId = plan.TenantId,
                ActorUserId = plan.OwnerId, Action = AuditAction.Created, EntityType = "Synthetic",
                EntityId = plan.OwnerId.ToString(), Summary = "Prior history", OccurredAt = now.AddDays(-1),
                EventType = "synthetic-created", Result = "succeeded" });
            await db.SaveChangesAsync();
        }
        var store = fixture.ServiceProvider.GetRequiredService<IIdentityLinkStore>();
        // EF alone creates the table. No case is eligible until the guard verifies journal protection.
        Assert.Null(await store.EligibleMembershipAsync(plan, customerEmail, default));
        await MigrationDriftGuard.MigrateAsync(db);
        Assert.Equal(membership, await store.EligibleMembershipAsync(plan, customerEmail, default));
        var failing = new IdentityLinkService(new EfIdentityLinkStore(db, new FailAudit()),
            fixture.ServiceProvider.GetRequiredService<IApplicationTransaction>(), clock);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.ChangeAsync(plan,
            new(plan.WorkforceDirectoryId, plan.OwnerId, Email, solo, now, now.AddMinutes(5), now, solo), LinkStep.Requested, default));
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

        string? signature = null;
        string? challenge = null;
        async Task<HttpStatusCode> Send(string operation, string token, Guid? tenant = null,
            bool legacyBody = false)
        {
            var probe = operation == "probe";
            var path = probe ? "/api/probe" : operation == "confirm" ? "/api/me/identity-links/confirm"
                : $"/api/platform/identity-links/{operation}";
            using var request = new HttpRequestMessage(probe ? HttpMethod.Get : HttpMethod.Post, path);
            request.Headers.Authorization = new("Bearer", token);
            request.Headers.Add(ApiSecurityExtensions.TenantSelectionHeader, (tenant ?? plan.TenantId).ToString());
            if (!probe) request.Content = solo && !legacyBody
                ? JsonContent.Create(new { plan.CaseId, singleOperator = true, signature })
                : migrate && !legacyBody && operation != "revoke"
                ? JsonContent.Create(new { plan.CaseId, confirmEmailMigration = true })
                : JsonContent.Create(new { plan.CaseId });
            using var response = await client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.OK && operation == "challenge")
                challenge = (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["challenge"];
            if (response.StatusCode == HttpStatusCode.OK && probe)
                Assert.Equal($"{plan.OwnerId}/{plan.CustomerId}/{RoleCatalog.Owner}", await response.Content.ReadAsStringAsync());
            return response.StatusCode;
        }

        var owner = Token(plan.OwnerId, age: 3);
        var reviewer = Token(plan.ReviewerId, reviewer: true, email: "Operator@example.invalid", age: 3);
        var customer = Token(plan.CustomerId, true, email: customerEmail, age: 3);
        Task<string> StoredEmail() => db.Users.AsNoTracking().Where(u => u.Id == plan.OwnerId)
            .Select(u => u.Email).SingleAsync();
        var events = db.AuditLogEntries.AsNoTracking()
            .Where(a => a.TenantId == plan.TenantId && a.Id != previousAuditId);
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", customer));
        if (plan.SingleOperator is { } single)
        {
            var strong = Token(plan.OwnerId, reviewer: true, age: 3, mfa: true);
            Assert.Equal(HttpStatusCode.NotFound, await Send("request", strong, legacyBody: true));
            Assert.Equal(HttpStatusCode.NotFound, await Send("request", strong, otherTenantId));
            Assert.Equal(HttpStatusCode.NotFound, await Send("request", reviewer));
            Assert.Equal(HttpStatusCode.NotFound, await Send("request", Token(plan.OwnerId, age: 3, mfa: true)));
            Assert.Equal(HttpStatusCode.NoContent, await Send("request", strong));
            Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", customer));
            clock.Now = now.AddSeconds(90);
            var confirmationToken = Token(plan.CustomerId, true, age: 1);
            Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(plan.CustomerId, true, email: Target, age: 1)));
            Assert.Equal(HttpStatusCode.NoContent, await Send("confirm", confirmationToken));
            Assert.Equal(HttpStatusCode.NotFound, await Send("challenge", strong));
            var delivery = fixture.ServiceProvider.GetRequiredService<RecoveryNoticeDelivery>();
            notices.Fail = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => delivery.DeliverAsync(plan, default));
            Assert.False(await store.NoticeSentAsync(plan.CaseId, LinkStep.Requested, default));
            notices.Fail = false;
            await delivery.DeliverAsync(plan, default);
            await delivery.DeliverAsync(plan, default);
            Assert.Equal(HttpStatusCode.NotFound, await Send("challenge", reviewer));
            Assert.Equal(HttpStatusCode.OK, await Send("challenge", strong));
            Assert.NotNull(challenge);
            string Sign(string value) => Convert.ToBase64String(signingKey.SignData(
                System.Text.Encoding.UTF8.GetBytes(value), HashAlgorithmName.SHA256));
            signature = Sign(challenge + "altered");
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", strong));
            signature = Sign(challenge);
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", strong, otherTenantId));
            Assert.Equal(2, await events.CountAsync());
            var actor = new LinkActor(plan.WorkforceDirectoryId, plan.OwnerId, Email, true,
                now, now.AddMinutes(5), now, true);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                failing.ChangeAsync(plan, actor, LinkStep.Approved, default, signature));
            Assert.Equal(2, (await store.HistoryAsync(plan, default)).Count);
            var approvals = await Task.WhenAll(Send("approve", strong), Send("approve", strong));
            Assert.Contains(HttpStatusCode.NoContent, approvals);
            Assert.Contains(HttpStatusCode.NotFound, approvals);
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", confirmationToken));
            var activated = Token(plan.CustomerId, true);
            clock.Now = now.AddMinutes(3);
            Assert.Equal(HttpStatusCode.OK, await Send("probe", activated));
            Assert.Null(await store.EligibleMembershipAsync(this.plan with { CaseId = Guid.NewGuid() }, Email, default));
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", activated, otherTenantId));
            Assert.Equal(Email, await StoredEmail());
            Assert.Equal(HttpStatusCode.NoContent, await Send("revoke", Token(plan.OwnerId)));
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", activated));
            await delivery.DeliverAsync(plan, default);
            await delivery.DeliverAsync(plan, default);
            Assert.Equal(new[] { LinkStep.Requested, LinkStep.Confirmed, LinkStep.Approved, LinkStep.Revoked }, notices.Sent);
            Assert.Equal(4, await events.CountAsync());
            Assert.False(single.Open(single.EndsAt));
            await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
                db.Database.ExecuteSqlRawAsync("DELETE FROM gccs.single_owner_events WHERE false"));
            return;
        }
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", reviewer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", Token(plan.OwnerId, age: 20)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", owner, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", customer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("request", Token(plan.OwnerId, age: 3, expired: true)));
        Assert.False(await events.AnyAsync());
        if (migrate)
        {
            Assert.Equal(HttpStatusCode.NotFound, await Send("request", owner, legacyBody: true));
            Assert.Equal(HttpStatusCode.NotFound, await Send("request", Token(plan.OwnerId, email: Target, age: 3)));
            Assert.Null(await store.EligibleMembershipAsync(plan with { ReplacementEmail = "other@example.invalid" }, null, default));
            Assert.Null(await store.EligibleMembershipAsync(plan with { OriginalEmail = "stale@example.invalid" }, null, default));
        }
        var race = await Task.WhenAll(Send("request", owner), Send("request", owner));
        Assert.Contains(HttpStatusCode.NoContent, race);
        Assert.Contains(HttpStatusCode.NotFound, race);
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("confirm", owner));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("confirm", Token(plan.CustomerId, true, directory: Guid.NewGuid(), age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(Guid.NewGuid(), true, age: 3)));
        Assert.Equal(migrate ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound,
            await Send("confirm", Token(plan.CustomerId, true, email: null, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(plan.CustomerId, true, email: "other@example.invalid", age: 3)));
        if (migrate)
        {
            Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", Token(plan.CustomerId, true, age: 3)));
            Assert.Equal(HttpStatusCode.NotFound, await Send("confirm", customer, legacyBody: true));
            Assert.Equal(HttpStatusCode.Unauthorized,
                await Send("confirm", Token(plan.CustomerId, true, email: Target, age: 3, alias: Email)));
            var changed = plan with { ReplacementEmail = "changed@example.invalid" };
            Assert.False(IdentityLink.CanAppend(changed, await store.HistoryAsync(changed, default), LinkStep.Confirmed, now));
            Assert.False(IdentityLink.CanAppend(this.plan, await store.HistoryAsync(this.plan, default), LinkStep.Confirmed, now));
        }
        Assert.Equal(HttpStatusCode.NoContent, await Send("confirm", customer));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(plan.OwnerId, reviewer: true, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(plan.ReviewerId, age: 3)));
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(Guid.NewGuid(), reviewer: true, age: 3)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", customer));
        Assert.Equal(Email, await StoredEmail());
        if (migrate)
        {
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", Token(plan.ReviewerId, reviewer: true, email: Target, age: 3)));
            foreach (var address in new[] { Target + " ", " " + Email, "invalid", Email.ToUpperInvariant() })
                Assert.Equal(HttpStatusCode.NotFound, await Send("approve",
                    Token(plan.ReviewerId, reviewer: true, email: address, age: 3)));
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer, otherTenantId));
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer, legacyBody: true));
            Assert.Equal(Email, await StoredEmail());
            Assert.Equal(2, (await store.HistoryAsync(plan, default)).Count);
            Assert.Equal(2, await events.CountAsync());
            var approval = new LinkActor(plan.WorkforceDirectoryId, plan.ReviewerId, "operator@example.invalid",
                true, now, now.AddMinutes(5), now);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                failing.ChangeAsync(plan, approval, LinkStep.Approved, default));
            Assert.Equal("Synthetic audit failure", error.Message);
            Assert.Equal(Email, await StoredEmail());
            Assert.Equal(2, (await store.HistoryAsync(plan, default)).Count);
            Assert.Equal(2, await events.CountAsync());

            var invite = new TenantInvitationEntity { Id = Guid.NewGuid(), TenantId = otherTenantId,
                Email = Target.ToUpperInvariant(), Status = TenantInvitationStatus.Pending, RoleName = RoleCatalog.Owner,
                CreatedAt = now, ExpiresAt = now.AddDays(1) };
            db.TenantInvitations.Add(invite);
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
            Assert.Equal(Email, await StoredEmail());
            invite.Status = TenantInvitationStatus.Revoked;
            await db.SaveChangesAsync();
            await using (var competitor = await db.Database.BeginTransactionAsync())
            {
                await db.Database.ExecuteSqlRawAsync("LOCK TABLE gccs.users IN ROW EXCLUSIVE MODE");
                Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
                Assert.Equal(Email, await StoredEmail());
                await competitor.RollbackAsync();
            }
            var approvals = await Task.WhenAll(Send("approve", reviewer), Send("approve", reviewer));
            Assert.Contains(HttpStatusCode.NoContent, approvals);
            Assert.Contains(HttpStatusCode.NotFound, approvals);
            Assert.Equal(Target, await StoredEmail());
            Assert.Equal(1, await events.CountAsync(a => a.EventType == "owner-email-migration-approved"));
            Assert.All(await events.ToListAsync(), a => Assert.DoesNotContain("@example.invalid",
                System.Text.Json.JsonSerializer.Serialize(a)));
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, await Send("approve", reviewer));
        }
        Assert.Equal(HttpStatusCode.NotFound, await Send("approve", reviewer));
        clock.Now = DateTimeOffset.UtcNow.AddMinutes(1);
        var fresh = Token(plan.CustomerId, true, email: customerEmail);
        if (migrate)
            Assert.Equal(HttpStatusCode.Unauthorized, await Send("probe", Token(plan.CustomerId, true)));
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
        if (migrate)
        {
            var prior = await db.AuditLogEntries.AsNoTracking().SingleAsync(a => a.Id == previousAuditId);
            Assert.Equal("Prior history", prior.Summary);
            Assert.Equal(plan.OwnerId, prior.ActorUserId);
            var grant = await db.Set<UserRoleEntity>().AsNoTracking().SingleAsync();
            Assert.Equal(plan.OwnerId, grant.UserId);
            Assert.Equal(roleId, grant.RoleId);
            var permissions = await db.Set<RolePermissionEntity>().AsNoTracking()
                .Where(p => p.RoleId == roleId).Select(p => p.Permission).ToArrayAsync();
            Assert.Equal(RoleCatalog.GetPermissions(RoleCatalog.Owner).Order(), permissions.Order());
        }
        Assert.Equal(customerEmail, await StoredEmail());
        Assert.Equal(4, journal.Length);
        Assert.Equal(4, await events.CountAsync());
        Assert.Equal(1, await events.CountAsync(e => e.ActorUserId == plan.CustomerId));
        Assert.Equal(addSecondMembership ? 1 : 2, await events.CountAsync(e => e.ActorUserId == plan.ReviewerId));
        Assert.Equal(addSecondMembership ? 2 : 1, await events.CountAsync(e => e.ActorUserId == plan.OwnerId));
        Assert.Equal(plan.OwnerId, (await db.Users.AsNoTracking().SingleAsync(u => u.TenantId == plan.TenantId)).Id);
        Assert.Equal(RoleCatalog.Owner, (await db.TenantMemberships.AsNoTracking().SingleAsync(m => m.Id == membership)).RoleName);
    }
}
