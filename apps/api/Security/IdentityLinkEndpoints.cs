using System.Security.Claims;
using Gccs.Application.Identity;
using Gccs.Domain.Identity;
using Gccs.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Gccs.Api.Security;

internal static class IdentityLinkEndpoints
{
    private sealed record Registry(IdentityLinkPlan[] Plans);
    private sealed record Confirmation;
    internal sealed record Decision(Guid CaseId, bool ConfirmEmailMigration = false,
        bool SingleOperator = false, string? Signature = null);

    internal static void AddIdentityLinks(this IServiceCollection services, IConfiguration config,
        bool developmentAuth, IWebHostEnvironment environment)
    {
        // The default array binder can silently drop an invalid case, removing its subject reservation.
        var section = config.GetSection("Authentication:IdentityLinks");
        if (!string.IsNullOrEmpty(section.Value))
            throw new InvalidOperationException("Identity recovery configuration must be an array.");
        var plans = section.GetChildren().Select((entry, index) =>
        {
            if (entry.Key != index.ToString(System.Globalization.CultureInfo.InvariantCulture) || entry.Value != null)
                throw new InvalidOperationException("Invalid identity recovery case index.");
            return entry.Get<IdentityLinkPlan>(options => options.ErrorOnUnknownConfiguration = true)
                ?? throw new InvalidOperationException("Missing identity recovery case.");
        }).ToArray();
        if (plans.Length == 0) return;
        var subjects = plans.SelectMany(p => new[] { p.OwnerId, p.CustomerId }).ToHashSet();
        if (developmentAuth || !config.GetValue("Security:MembershipAuthorization:Enforce", !environment.IsDevelopment())
            || string.IsNullOrWhiteSpace(config["Authentication:Customer:Authority"])
            || string.IsNullOrWhiteSpace(config["Authentication:Customer:Audience"])
            || plans.Any(p => !p.Valid || (p.SingleOperator is null && subjects.Contains(p.ReviewerId)))
            || subjects.Count != plans.Length * 2 || plans.DistinctBy(p => p.CaseId).Count() != plans.Length)
            throw new InvalidOperationException("Identity recovery requires distinct pinned identities and enforced JWT membership.");
        if (plans.Any(p => p.SingleOperator != null))
        {
            if (plans.Length != 1 || !config.GetValue<bool>("Security:SingleOperatorRecovery:Enabled")
                || !config.GetValue<bool>("InvitationDelivery:Enabled")
                || !config.GetValue("InvitationDelivery:UseManagedIdentity", true))
                throw new InvalidOperationException("Single-operator recovery requires one explicit case and managed notifications.");
            services.AddScoped<IRecoveryNoticeSender, RecoveryNoticeSender>();
            services.AddScoped<RecoveryNoticeDelivery>();
            services.AddHostedService(sp => new RecoveryNoticeWorker(plans[0],
                sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ILogger<RecoveryNoticeWorker>>()));
        }
        services.AddSingleton(new Registry(plans));
        services.AddScoped<IdentityLinkService>();
    }

    internal static void MapIdentityLinks(this WebApplication app)
    {
        var registry = app.Services.GetService<Registry>();
        if (registry is null) return;

        Map("/api/platform/identity-links/request", LinkStep.Requested);
        Map("/api/platform/identity-links/approve", LinkStep.Approved);
        Map("/api/platform/identity-links/revoke", LinkStep.Revoked);
        Map("/api/me/identity-links/confirm", LinkStep.Confirmed).WithMetadata(new Confirmation());

        if (registry.Plans.Any(p => p.SingleOperator != null))
            app.MapPost("/api/platform/identity-links/challenge", async (Decision decision, HttpContext context,
                IdentityLinkService service, CancellationToken ct) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                var plan = registry.Plans.SingleOrDefault(p => p.CaseId == decision.CaseId);
                var actor = ReadActor(context.User, false, false);
                if (decision.SingleOperator && !decision.ConfirmEmailMigration && plan != null && actor != null &&
                    InScope(context, plan) && await service.ChallengeAsync(plan, actor, ct) is { } challenge)
                    return Results.Ok(new { challenge });
                return ApiProblemDetails.Create(context, "Recovery unavailable",
                    "The identity recovery decision is unavailable.", 404, "identity_recovery_unavailable");
            }).RequireAuthorization().RequireRateLimiting("api").AllowWithoutTenantMembership();

        RouteHandlerBuilder Map(string path, LinkStep step) =>
            app.MapPost(path, async (Decision decision, HttpContext context, IdentityLinkService service, CancellationToken ct) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                var plan = registry.Plans.SingleOrDefault(p => p.CaseId == decision.CaseId);
                var actor = ReadActor(context.User, step == LinkStep.Confirmed,
                    (plan?.ReplacementEmail != null && step != LinkStep.Revoked) ||
                    (plan?.SingleOperator != null && step == LinkStep.Confirmed));
                // A legacy case-only approval must never authorize an address change.
                if (plan != null && actor != null && InScope(context, plan)
                    && (step == LinkStep.Revoked ||
                        (decision.ConfirmEmailMigration == (plan.ReplacementEmail != null)
                            && decision.SingleOperator == (plan.SingleOperator != null)))
                    && await service.ChangeAsync(plan, actor, step, ct, decision.Signature))
                    return Results.NoContent();
                return ApiProblemDetails.Create(context, "Recovery unavailable",
                    "The identity recovery decision is unavailable.", 404, "identity_recovery_unavailable");
            }).RequireAuthorization().RequireRateLimiting("api").AllowWithoutTenantMembership();
    }

    private static bool InScope(HttpContext context, IdentityLinkPlan plan) =>
        !context.Request.Headers.TryGetValue(ApiSecurityExtensions.TenantSelectionHeader, out var selected)
        || (Guid.TryParse(selected.ToString(), out var tenant) && tenant == plan.TenantId);

    private static LinkActor? ReadActor(ClaimsPrincipal principal, bool customer, bool requireEmail)
    {
        var plane = customer ? ApiSecurityExtensions.CustomerAuthenticationPlane : ApiSecurityExtensions.WorkforceAuthenticationPlane;
        var scope = customer ? "access_as_customer" : "access_as_user";
        if (!principal.HasClaim(ApiSecurityExtensions.AuthenticationPlaneClaimType, plane)
            || principal.FindFirstValue("scp")?.Split(' ').Contains(scope) != true
            || !Guid.TryParse(principal.FindFirstValue("tid"), out var directory)
            || !Guid.TryParse(principal.FindFirstValue("oid"), out var subject)
            || !long.TryParse(principal.FindFirstValue("iat"), out var issued) || issued is < 1 or > 253402300799
            || !long.TryParse(principal.FindFirstValue("exp"), out var expires) || expires is < 1 or > 253402300799)
            return null;
        var notBefore = 0L;
        if (principal.FindFirstValue("nbf") is string start &&
            (!long.TryParse(start, out notBefore) || notBefore is < 0 or > 253402300799)) return null;
        var email = principal.FindFirstValue(ClaimTypes.Email);
        if (requireEmail)
        {
            // Neither a username fallback nor conflicting aliases prove a migration address.
            var addresses = principal.Claims.Where(c => c.Type is "email" or "emails")
                .Select(c => c.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (addresses.Length != 1 || !string.Equals(addresses[0], email, StringComparison.OrdinalIgnoreCase))
                return null;
        }
        return new(directory, subject, email,
            !customer && principal.HasClaim("roles", PlatformAuthorization.PlatformOperatorRole),
            DateTimeOffset.FromUnixTimeSeconds(issued), DateTimeOffset.FromUnixTimeSeconds(expires),
            DateTimeOffset.FromUnixTimeSeconds(notBefore), !customer && principal.HasClaim("amr", "mfa"));
    }

    internal static async Task ResolveAsync(TokenValidatedContext context)
    {
        var http = context.HttpContext;
        var registry = http.RequestServices.GetService<Registry>();
        if (registry == null || context.Principal?.Identity is not ClaimsIdentity identity ||
            !Guid.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var subject)) return;
        var plan = registry.Plans.SingleOrDefault(p => p.CustomerId == subject || p.OwnerId == subject);
        if (plan == null) return;

        // Only the proof route accepts a pending identity. It never runs as the existing owner.
        var actor = ReadActor(context.Principal, true, plan.ReplacementEmail != null || plan.SingleOperator != null);
        if (actor != null && subject == plan.CustomerId && actor.Directory == plan.CustomerDirectoryId && InScope(http, plan))
        {
            if (http.GetEndpoint()?.Metadata.GetMetadata<Confirmation>() != null) return;
            if (!http.Request.Path.StartsWithSegments("/api/invitations") &&
                await http.RequestServices.GetRequiredService<IdentityLinkService>()
                    .ResolveAsync(plan, actor, http.RequestAborted))
            {
                foreach (var claim in identity.FindAll(ClaimTypes.NameIdentifier).ToArray()) identity.RemoveClaim(claim);
                identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, plan.OwnerId.ToString()));
                return;
            }
        }
        context.Fail("Customer identity unavailable.");
    }
}
