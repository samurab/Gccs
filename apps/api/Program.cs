using System.Security.Claims;
using System.Text.Json.Serialization;
using Gccs.Api.Security;
using Gccs.Api.LocalDevelopment;
using Gccs.Api.Operations;
using Gccs.Api;
using Gccs.Application.Audit;
using Gccs.Application.Ai;
using Gccs.Application.Calendar;
using Gccs.Application.Common;
using Gccs.Application.Companies;
using Gccs.Application.Cmmc;
using Gccs.Application.Compliance;
using Gccs.Application.Contracts;
using Gccs.Application.Demo;
using Gccs.Application.Evidence;
using Gccs.Application.Identity;
using Gccs.Application.Labor;
using Gccs.Application.Marketing;
using Gccs.Application.NoCui;
using Gccs.Application.Notifications;
using Gccs.Application.Repositories;
using Gccs.Application.Reports;
using Gccs.Application.Subcontractors;
using Gccs.Application.Tasks;
using Gccs.Application.Tenancy;
using Gccs.Domain.Cmmc;
using Gccs.Domain.Common;
using Gccs.Domain.Compliance;
using Gccs.Domain.Contracts;
using Gccs.Domain.Identity;
using Gccs.Domain.Tenancy;
using Gccs.Infrastructure;
using Gccs.Infrastructure.Compliance;
using Gccs.Infrastructure.Persistence;
using Gccs.Infrastructure.Marketing;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Test hosts and EF tooling must execute their normal startup path.
using var developmentStartup = System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly
    ? await ExistingDevelopmentApi.CoordinateStartupAsync(builder.Configuration, builder.Environment)
    : null;
if (developmentStartup?.ExistingUrl is { } existingApiUrl)
{
    Console.WriteLine($"FeDril API is already running and healthy at {existingApiUrl}. Using the existing instance; no new API was started.");
    return;
}

LocalDependencyOptions.ValidateRequiredConfiguration(builder.Configuration);

var releaseVersion = builder.Configuration["Gccs:Release:Version"]
    ?? typeof(Program).Assembly.GetName().Version?.ToString(3)
    ?? "development";
var releaseCandidateTag = builder.Configuration["Gccs:Release:CandidateTag"];
var releaseTag = builder.Configuration["Gccs:Release:ReleaseTag"];
var releaseCommitSha = builder.Configuration["Gccs:Release:CommitSha"];
var releaseBuildId = builder.Configuration["Gccs:Release:BuildId"];

var invitationDeliveryEnabled = builder.Configuration.GetValue("InvitationDelivery:Enabled", false);
if (invitationDeliveryEnabled)
{
    var publicWebBaseUrl = builder.Configuration["InvitationDelivery:PublicWebBaseUrl"];
    var endpoint = builder.Configuration["InvitationDelivery:Endpoint"];
    var connectionString = builder.Configuration["InvitationDelivery:ConnectionString"];
    var provider = builder.Configuration["InvitationDelivery:Provider"];
    var senderAddress = builder.Configuration["InvitationDelivery:SenderAddress"];
    var useManagedIdentity = builder.Configuration.GetValue("InvitationDelivery:UseManagedIdentity", true);
    if (!Uri.TryCreate(publicWebBaseUrl, UriKind.Absolute, out var publicWebUri) ||
        (!builder.Environment.IsDevelopment() && publicWebUri.Scheme != Uri.UriSchemeHttps) ||
        !string.Equals(provider, "AzureCommunicationServices", StringComparison.OrdinalIgnoreCase) ||
        string.IsNullOrWhiteSpace(senderAddress) ||
        !Gccs.Infrastructure.Communication.AzureCommunicationEmailConfiguration.HasHttpsEndpoint(
            useManagedIdentity, endpoint, connectionString))
    {
        throw new InvalidOperationException(
            "Enabled invitation delivery requires a valid public web URL, sender address, and Azure Communication Services credential configuration.");
    }
}

var demoOptions = builder.Configuration.GetSection(DemoRequestOptions.SectionName).Get<DemoRequestOptions>() ?? new DemoRequestOptions();
DemoRequestOptions.ValidateEnabledConfiguration(demoOptions, builder.Environment.IsDevelopment());
var demoRequestsEnabled = demoOptions.Enabled;

if (!builder.Environment.IsDevelopment())
{
    var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
    if (allowedOrigins is null || allowedOrigins.Length == 0 || allowedOrigins.Any(origin =>
        string.IsNullOrWhiteSpace(origin) ||
        origin != origin.Trim() ||
        !origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        origin.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
        origin.Contains('*') ||
        // URI normalization can conceal path segments in the configured value.
        origin.AsSpan("https://".Length).IndexOfAny("/\\?#@") >= 0 ||
        !Uri.TryCreate(origin, UriKind.Absolute, out var originUri) ||
        string.IsNullOrEmpty(originUri.Host)))
    {
        throw new InvalidOperationException("Non-Development CORS origins must be explicit HTTPS origins without localhost, wildcards, credentials, paths, queries, or fragments.");
    }

    var allowedHosts = builder.Configuration["AllowedHosts"];
    if (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Split(';', StringSplitOptions.TrimEntries)
        .Any(host =>
        {
            try
            {
                // Match the middleware's IDN normalization before checking universal hosts.
                return host.Length == 0 || new HostString(host).ToUriComponent() is "*" or "0.0.0.0" or "[::]";
            }
            catch (ArgumentException)
            {
                return true;
            }
        }))
    {
        throw new InvalidOperationException("Non-Development AllowedHosts must contain explicit hosts or subdomain patterns without empty entries or universal wildcards.");
    }
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("web", policy =>
    {
        policy
            .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:3000"])
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddOpenApi();
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddGccsTelemetryPrivacy(builder.Configuration);
    builder.Services.AddApplicationInsightsTelemetry();
}
var taskSearchCursorOptions = builder.Configuration
    .GetSection(TaskSearchCursorOptions.SectionName)
    .Get<TaskSearchCursorOptions>() ?? new TaskSearchCursorOptions();
TaskSearchCursorOptions.Validate(taskSearchCursorOptions);
builder.Services.AddSingleton(taskSearchCursorOptions);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<D01RuntimeDiagnosticObserver>();
builder.Services.AddSingleton<IComplianceTaskCursorCodec, TaskSearchCursorProtector>();
builder.Services.AddSingleton<TaskCompatibilityTelemetry>();
builder.Services.AddHostedService<TaskCompatibilityTelemetryHeartbeatService>();
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = ApiProblemDetails.Customize;
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddHttpClient();
builder.Services.Configure<LocalDependencyOptions>(builder.Configuration.GetSection(LocalDependencyOptions.SectionName));
builder.Services.AddScoped<LocalDependencyHealthService>();
builder.Services.AddGccsApiSecurity(builder.Configuration, builder.Environment);
builder.Services.AddGccsInfrastructure(
    builder.Configuration, allowDevelopmentLoopbackHttp: builder.Environment.IsDevelopment());
builder.Services.AddSingleton(_ => new DataHandlingNoticePackage(
    ComplianceContentPackageLocator.FindPackageRoot(builder.Environment.ContentRootPath)));
builder.Services.AddScoped<CurrentDataHandlingNoticeService>();
builder.Services.AddScoped<ICurrentDataHandlingNoticeGuard>(provider =>
    provider.GetRequiredService<CurrentDataHandlingNoticeService>());
if (string.Equals(
    demoOptions.Provider,
    DemoRequestOptions.DevelopmentCaptureProvider,
    StringComparison.OrdinalIgnoreCase))
{
    builder.Services.RemoveAll<IDemoRequestDeliveryTransport>();
    builder.Services.AddScoped<IDemoRequestDeliveryTransport, DevelopmentCaptureDemoRequestDeliveryTransport>();
}
else if (string.Equals(
    demoOptions.Provider,
    DemoRequestOptions.DevelopmentRequesterEmailProvider,
    StringComparison.OrdinalIgnoreCase))
{
    builder.Services.RemoveAll<IDemoRequestDeliveryTransport>();
    builder.Services.AddScoped<AzureCommunicationDemoRequestEmailSender>();
    builder.Services.AddScoped<IDemoRequestDeliveryTransport, DevelopmentRequesterEmailDemoRequestDeliveryTransport>();
}
builder.Services.AddHostedService<DemoRequestDeliveryWorker>();
builder.Services.Configure<ExtractionProcessingOptions>(
    builder.Configuration.GetSection(ExtractionProcessingOptions.SectionName));
builder.Services.Configure<ReportExportProcessingOptions>(
    builder.Configuration.GetSection(ReportExportProcessingOptions.SectionName));
builder.Services.Configure<DueDateReminderProcessingOptions>(
    builder.Configuration.GetSection(DueDateReminderProcessingOptions.SectionName));
builder.Services.Configure<PortalPackageLifecycleProcessingOptions>(
    builder.Configuration.GetSection(PortalPackageLifecycleProcessingOptions.SectionName));
if (builder.Environment.IsDevelopment() &&
    builder.Configuration.GetValue("Security:DevelopmentTesting:Enabled", false) &&
    builder.Configuration.GetValue("Security:DevelopmentAuth:Enabled", false))
{
    builder.Services.AddGccsDevelopmentTestingInfrastructure(builder.Configuration);
}
if (invitationDeliveryEnabled)
{
    builder.Services.AddHostedService<InvitationDeliveryWorker>();
    builder.Services.AddHostedService<AssignmentEmailDeliveryWorker>();
}
if (builder.Configuration.GetValue("ExtractionProcessing:Enabled", true) &&
    !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    builder.Services.AddHostedService<ExtractionJobWorker>();
}
if (builder.Configuration.GetValue("ReportExportProcessing:Enabled", true) &&
    !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    builder.Services.AddHostedService<ReportExportWorker>();
}
if (builder.Configuration.GetValue("ObjectCleanupProcessing:Enabled", true) &&
    !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    builder.Services.AddHostedService<ObjectCleanupWorker>();
}
if (builder.Configuration.GetValue("AiOutputRetentionProcessing:Enabled", true) &&
    !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    builder.Services.AddHostedService<AiOutputRetentionWorker>();
}
if (builder.Configuration.GetValue("DueDateReminderProcessing:Enabled", true) &&
    !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    builder.Services.AddHostedService<DueDateReminderWorker>();
}
if (builder.Configuration.GetValue("PortalPackageLifecycleProcessing:Enabled", true) &&
    !string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    builder.Services.AddHostedService<PortalPackageLifecycleWorker>();
}
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<DevelopmentTenantBootstrapper>();
}

var app = builder.Build();

if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("GccsDatabase")))
{
    using var migrationScope = app.Services.CreateScope();
    var dbContext = migrationScope.ServiceProvider.GetRequiredService<GccsDbContext>();
    await dbContext.Database.MigrateAsync();
    await MvpModuleCatalogSeeder.SyncAsync(dbContext);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseGccsCorrelationIds();
app.UseGccsApiFailureLogging();
app.UseGccsApiProblemDetails();
app.UseGccsSecurityHeaders();
app.UseCors("web");
app.UseAuthentication();
app.UseRateLimiter();
app.UseGccsTenantMembershipAuthorization(builder.Configuration, app.Environment);
app.UseAuthorization();

app.MapGet("/health", async (LocalDependencyHealthService healthService, CancellationToken cancellationToken) =>
{
    var localDependencies = await healthService.CheckAsync(cancellationToken);
    var response = new
    {
        status = localDependencies.IsHealthy ? "ok" : "degraded",
        service = "gccs-api",
        version = releaseVersion,
        candidateTag = releaseCandidateTag,
        releaseTag,
        commitSha = releaseCommitSha,
        buildId = releaseBuildId,
        dataPosture = "No-CUI / compliance management only",
        checkedAt = DateTimeOffset.UtcNow,
        dependencies = localDependencies.Dependencies
    };

    return localDependencies.IsHealthy
        ? Results.Ok(response)
        : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
})
.AllowAnonymous()
.WithName("Health");

app.MapPost("/api/public/demo-requests", async (
    SubmitDemoRequest request,
    DemoRequestService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!demoRequestsEnabled)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Demo requests unavailable",
            "Online demo requests are temporarily unavailable.",
            StatusCodes.Status503ServiceUnavailable,
            "demo_requests_unavailable");
    }

    try
    {
        return Results.Accepted(value: await service.SubmitAsync(request, cancellationToken));
    }
    catch (DemoRequestValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Demo request invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.AllowAnonymous()
.RequireRateLimiting("demoRequests")
.WithMetadata(new RequestSizeLimitAttribute(16_384))
.WithName("SubmitPublicDemoRequest");

app.MapPost("/api/public/demo-request-details/context", async (
    DemoFollowUpTokenRequest request,
    DemoFollowUpService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!demoRequestsEnabled)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Demo follow-up unavailable",
            "Online demo follow-up is temporarily unavailable.",
            StatusCodes.Status503ServiceUnavailable,
            "demo_follow_up_unavailable");
    }

    var context = await service.GetContextAsync(request.Token, cancellationToken);
    return context is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Follow-up link unavailable",
            "This demo follow-up link is invalid or unavailable.",
            StatusCodes.Status404NotFound,
            "demo_follow_up_not_found")
        : Results.Ok(context);
})
.AllowAnonymous()
.RequireRateLimiting("demoRequests")
.WithMetadata(new RequestSizeLimitAttribute(1_024))
.WithName("GetPublicDemoFollowUpContext");

app.MapPost("/api/public/demo-request-details/responses", async (
    SubmitDemoFollowUpResponse request,
    DemoFollowUpService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!demoRequestsEnabled)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Demo follow-up unavailable",
            "Online demo follow-up is temporarily unavailable.",
            StatusCodes.Status503ServiceUnavailable,
            "demo_follow_up_unavailable");
    }

    try
    {
        var receipt = await service.SubmitAsync(request, cancellationToken);
        return receipt is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Follow-up link unavailable",
                "This demo follow-up link is invalid or unavailable.",
                StatusCodes.Status404NotFound,
                "demo_follow_up_not_found")
            : Results.Ok(receipt);
    }
    catch (DemoFollowUpValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Demo follow-up response invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (DemoFollowUpStateException exception)
    {
        var expired = exception.Disposition == DemoFollowUpSubmissionDisposition.Expired;
        return ApiProblemDetails.Create(
            httpContext,
            expired ? "Follow-up link expired" : "Follow-up already answered",
            exception.Message,
            expired ? StatusCodes.Status410Gone : StatusCodes.Status409Conflict,
            expired ? "demo_follow_up_expired" : "demo_follow_up_already_responded");
    }
})
.AllowAnonymous()
.RequireRateLimiting("demoRequests")
.WithMetadata(new RequestSizeLimitAttribute(12_288))
.WithName("SubmitPublicDemoFollowUpResponse");

var platformApi = app.MapGroup("/api/platform")
    .RequireAuthorization()
    .RequireRateLimiting("api")
    .RequireAtomicMutations()
    .AllowWithoutTenantMembership();

platformApi.MapGet("/me/access", (
    ClaimsPrincipal user,
    IOptions<DemoRequestOptions> demoRequestOptions,
    TenantSubscriptionSettings subscriptionSettings,
    TimeProvider timeProvider) =>
{
    var deliveryMode = !demoRequestOptions.Value.Enabled
        ? "Disabled"
        : string.Equals(
            demoRequestOptions.Value.Provider,
            DemoRequestOptions.DevelopmentCaptureProvider,
            StringComparison.OrdinalIgnoreCase)
            ? "DevelopmentCapture"
            : "ExternalEmail";
    var serverToday = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
    return Results.Ok(new
    {
        userId = user.FindFirstValue(ClaimTypes.NameIdentifier),
        userEmail = user.FindFirstValue(ClaimTypes.Email),
        canProvisionTenants = PlatformAuthorization.CanProvisionTenants(user),
        canViewPlatformCustomers = PlatformAuthorization.CanViewPlatformCustomers(user),
        canManageTenantOnboarding = PlatformAuthorization.CanManageTenantOnboarding(user),
        canManageTenantSubscriptions = PlatformAuthorization.CanManageTenantSubscriptions(user),
        canManageDemoRequests = PlatformAuthorization.CanManageDemoRequests(user),
        demoRequestDeliveryMode = deliveryMode,
        invitationDeliveryMode = invitationDeliveryEnabled ? "ExternalEmail" : "Disabled",
        pilotTrialDateRules = new
        {
            minimumEndsOn = serverToday.AddDays(1),
            maximumEndsOn = serverToday.AddDays(subscriptionSettings.MaximumPilotDays),
            maximumPilotDays = subscriptionSettings.MaximumPilotDays
        },
        permissions = user
            .FindAll(PlatformAuthorization.PermissionClaimType)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order()
            .ToArray()
    });
})
.WithName("GetPlatformAccess");

platformApi.MapGet("/demo-requests", async (
    int page, int pageSize, IDemoRequestRepository repository, CancellationToken cancellationToken) =>
    Results.Ok(await repository.ListAsync(page == 0 ? 1 : page, pageSize == 0 ? 25 : pageSize, cancellationToken)))
    .RequireDemoRequestManagementPermission()
    .WithName("ListPlatformDemoRequests");

platformApi.MapGet("/demo-requests/calendar", async (
    DateTimeOffset from,
    DateTimeOffset to,
    DemoRequestCalendarService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ListAsync(from, to, cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Calendar range invalid",
            exception.Message,
            StatusCodes.Status400BadRequest,
            "calendar_range_invalid");
    }
})
    .RequireDemoRequestManagementPermission()
    .WithName("ListPlatformDemoRequestCalendar");

platformApi.MapPost("/demo-requests/{requestId:guid}/responses", async (
    Guid requestId, QueueDemoRequestResponse request, DemoRequestResponseService service,
    ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
        return ApiProblemDetails.Create(httpContext, "Invalid platform operator identity", "The authenticated platform operator identity is missing or invalid.", StatusCodes.Status401Unauthorized, "invalid_platform_operator_identity");
    try
    {
        var receipt = await service.QueueAsync(requestId, request, actorUserId, cancellationToken);
        return receipt is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The demo request was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Accepted(value: receipt);
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["templateKey"] = [exception.Message] });
    }
}).RequireDemoRequestManagementPermission()
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("QueuePlatformDemoRequestResponse");

if (app.Environment.IsDevelopment() &&
    string.Equals(
        demoOptions.Provider,
        DemoRequestOptions.DevelopmentCaptureProvider,
        StringComparison.OrdinalIgnoreCase))
{
    platformApi.MapPost("/demo-requests/{requestId:guid}/follow-ups/{followUpRequestId:guid}/development-preview", async (
        Guid requestId,
        Guid followUpRequestId,
        DemoFollowUpService service,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        httpContext.Response.Headers.Pragma = "no-cache";
        httpContext.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        var preview = await service.CreateDevelopmentPreviewAsync(requestId, followUpRequestId, cancellationToken);
        return preview is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "The development follow-up preview is not available.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(preview);
    })
    .RequireDemoRequestManagementPermission()
    .WithName("CreateDevelopmentDemoFollowUpPreview");
}

platformApi.MapPost("/demo-requests/{requestId:guid}/appointment-confirmation", async (
    Guid requestId,
    ConfirmDemoAppointment request,
    DemoAppointmentService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
        return ApiProblemDetails.Create(httpContext, "Invalid platform operator identity", "The authenticated platform operator identity is missing or invalid.", StatusCodes.Status401Unauthorized, "invalid_platform_operator_identity");

    try
    {
        var receipt = await service.ConfirmAsync(requestId, request, actorUserId, cancellationToken);
        return receipt is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The demo request was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(receipt);
    }
    catch (DemoAppointmentValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Appointment confirmation invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (DemoAppointmentConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Appointment confirmation conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "appointment_confirmation_conflict");
    }
}).RequireDemoRequestManagementPermission()
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("ConfirmPlatformDemoAppointment");

platformApi.MapPost("/tenants", async (
    PlatformTenantProvisioningRequest request,
    PlatformTenantProvisioningService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid platform operator identity",
            "The authenticated platform operator identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_platform_operator_identity");
    }

    var idempotencyKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty;

    try
    {
        var result = await service.ProvisionAsync(request, idempotencyKey, actorUserId, cancellationToken);
        return result.IsReplay
            ? Results.Ok(result)
            : Results.Created($"/api/platform/tenant-onboardings/{result.OnboardingId}", result);
    }
    catch (TenantProvisioningConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Tenant provisioning conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "tenant_provisioning_conflict");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenantOnboarding"] = [exception.Message]
        });
    }
})
.RequireTenantOnboardingManagementPermission()
.WithName("ProvisionPlatformTenant");

platformApi.MapGet("/tenant-onboardings", async (
    int page,
    int pageSize,
    TenantOnboardingStatus? status,
    PlatformTenantProvisioningService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ListAsync(
            page == 0 ? 1 : page,
            pageSize == 0 ? 25 : pageSize,
            status,
            cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenantOnboardings"] = [exception.Message]
        });
    }
})
.RequireTenantOnboardingManagementPermission()
.WithName("ListPlatformTenantOnboardings");

platformApi.MapPost("/tenant-onboardings/{onboardingId:guid}/cancel", async (
    Guid onboardingId,
    CancelPlatformTenantOnboardingRequest request,
    PlatformTenantProvisioningService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid platform operator identity",
            "The authenticated platform operator identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_platform_operator_identity");
    }

    try
    {
        var result = await service.CancelAsync(onboardingId, request, actorUserId, cancellationToken);
        return result is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Tenant onboarding was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(result);
    }
    catch (TenantOnboardingCancellationConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Tenant onboarding cancellation conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "tenant_onboarding_cancellation_conflict");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenantOnboardingCancellation"] = [exception.Message]
        });
    }
})
.RequireTenantOnboardingManagementPermission()
.WithName("CancelPlatformTenantOnboarding");

platformApi.MapPost("/tenant-onboardings/{onboardingId:guid}/owner-invitation/correct", async (
    Guid onboardingId,
    CorrectPlatformOwnerInvitationRequest request,
    PlatformTenantProvisioningService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid platform operator identity",
            "The authenticated platform operator identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_platform_operator_identity");
    }

    try
    {
        var result = await service.CorrectOwnerInvitationAsync(
            onboardingId,
            request,
            actorUserId,
            cancellationToken);
        return result is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Tenant onboarding was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(result);
    }
    catch (TenantOwnerInvitationCorrectionConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Owner invitation correction conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "tenant_owner_invitation_correction_conflict");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["ownerInvitationCorrection"] = [exception.Message]
        });
    }
})
.RequireTenantOnboardingManagementPermission()
.WithName("CorrectPlatformOwnerInvitation");

platformApi.MapGet("/customers", async (
    int page,
    int pageSize,
    string? search,
    TenantOnboardingType? customerType,
    TenantStatus? tenantStatus,
    TenantOnboardingStatus? onboardingStatus,
    SubscriptionStatus? subscriptionStatus,
    PlatformCustomerAttention? attention,
    PlatformCustomerSort? sort,
    PlatformCustomerService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ListAsync(
            page == 0 ? 1 : page,
            pageSize == 0 ? 25 : pageSize,
            search,
            customerType,
            tenantStatus,
            onboardingStatus,
            subscriptionStatus,
            attention,
            sort ?? PlatformCustomerSort.UpdatedDescending,
            cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["customers"] = [exception.Message]
        });
    }
})
.RequirePlatformCustomerViewPermission()
.WithName("ListPlatformCustomers");

platformApi.MapGet("/customers/{tenantId:guid}", async (
    Guid tenantId,
    PlatformCustomerService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var customer = await service.FindAsync(tenantId, cancellationToken);
    return customer is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "The platform customer was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(customer);
})
.RequirePlatformCustomerViewPermission()
.WithName("GetPlatformCustomer");

platformApi.MapGet("/tenant-subscriptions/{tenantId:guid}", async (
    Guid tenantId,
    TenantSubscriptionService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var subscription = await service.FindAsync(tenantId, cancellationToken);
    return subscription is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Tenant subscription was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(subscription);
})
.RequirePlatformCustomerViewPermission()
.WithName("GetPlatformTenantSubscription");

platformApi.MapGet("/tenant-subscriptions/pilots", async (
    int page,
    int pageSize,
    TenantSubscriptionService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ListPilotsAsync(
            page == 0 ? 1 : page,
            pageSize == 0 ? 25 : pageSize,
            cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["pilotSubscriptions"] = [exception.Message]
        });
    }
})
.RequireTenantSubscriptionManagementPermission()
.WithName("ListPlatformPilotSubscriptions");

platformApi.MapPost("/tenant-subscriptions/{tenantId:guid}/extend", async (
    Guid tenantId,
    ExtendPilotSubscriptionRequest request,
    TenantSubscriptionService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ExecuteSubscriptionTransition(
        user,
        httpContext,
        actorUserId => service.ExtendPilotAsync(
            tenantId,
            request,
            httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty,
            actorUserId,
            cancellationToken)))
.RequireTenantSubscriptionManagementPermission()
.WithName("ExtendPlatformPilotSubscription");

platformApi.MapPost("/tenant-subscriptions/{tenantId:guid}/expire", async (
    Guid tenantId,
    ChangePilotSubscriptionStatusRequest request,
    TenantSubscriptionService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ExecuteSubscriptionTransition(
        user,
        httpContext,
        actorUserId => service.ExpirePilotAsync(
            tenantId,
            request,
            httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty,
            actorUserId,
            cancellationToken)))
.RequireTenantSubscriptionManagementPermission()
.WithName("ExpirePlatformPilotSubscription");

platformApi.MapPost("/tenant-subscriptions/{tenantId:guid}/cancel", async (
    Guid tenantId,
    ChangePilotSubscriptionStatusRequest request,
    TenantSubscriptionService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ExecuteSubscriptionTransition(
        user,
        httpContext,
        actorUserId => service.CancelPilotAsync(
            tenantId,
            request,
            httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty,
            actorUserId,
            cancellationToken)))
.RequireTenantSubscriptionManagementPermission()
.WithName("CancelPlatformPilotSubscription");

platformApi.MapPost("/tenant-subscriptions/{tenantId:guid}/convert", async (
    Guid tenantId,
    ConvertPilotSubscriptionRequest request,
    TenantSubscriptionService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ExecuteSubscriptionTransition(
        user,
        httpContext,
        actorUserId => service.ConvertPilotAsync(
            tenantId,
            request,
            httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty,
            actorUserId,
            cancellationToken)))
.RequireTenantSubscriptionManagementPermission()
.WithName("ConvertPlatformPilotSubscription");

platformApi.MapPost("/tenant-invitations/{invitationId:guid}/resend", async (
    Guid invitationId,
    TenantInvitationService service,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid platform operator identity",
            "The authenticated platform operator identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_platform_operator_identity");
    }

    try
    {
        var invitation = await service.ResendPlatformAsync(invitationId, actorUserId, cancellationToken);
        return invitation is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Invitation was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(invitation);
    }
    catch (InvalidInvitationStateException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["invitation"] = [exception.Message] });
    }
})
.RequireTenantOnboardingManagementPermission()
.WithName("ResendPlatformTenantInvitation");

var api = app.MapGroup("/api")
    .RequireAuthorization()
    .RequireRateLimiting("api")
    .RequireRouteTenantScope()
    .RequireAtomicMutations();

var currentUserApi = api.MapGroup("/me")
    .AllowWithoutTenantMembership();

api.MapPortalPackageLifecycleEndpoints();
api.MapExternalPortalAccessEndpoints();
api.MapApprovedPackagePortalReviewEndpoints();
api.MapPortalReviewPackagePreparationEndpoints();

api.MapPost("/assistant/questions", async (
    AssistantQuestionApiRequest request,
    GuardedAssistantExperienceService service,
    ITenantContext tenantContext,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!AssistantAuthorization.CanAsk(user, request.WorkflowContext))
        return ApiProblemDetails.Create(httpContext, "Forbidden", "Assistant access is not available for this workflow context.",
            StatusCodes.Status403Forbidden, "forbidden");
    try
    {
        var answer = await service.AskAsync(
            new AiAssistantQuestionRequest(
                tenantContext.TenantId,
                tenantContext.UserId,
                request.Question,
                request.WorkflowContext,
                HasAssistantPermission: true,
                SourceAccess: AssistantAuthorization.AllowedSources(user)),
            cancellationToken);
        return Results.Ok(answer);
    }
    catch (AssistantExperienceException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(item => item.Key, item => item.Value),
            title: "Assistant question invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequireAnyPermission(Permission.ViewObligations, Permission.ViewContracts, Permission.ViewEvidence, Permission.ViewCmmc,
    Permission.ViewSubcontractors, Permission.ViewReports)
.WithName("AskGuardedAssistant");

api.MapGet("/assistant/answers/{answerId:guid}", async (
    Guid answerId,
    GuardedAssistantExperienceService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var answer = await service.GetAnswerAsync(answerId, tenantContext.TenantId, cancellationToken);
    return answer is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Assistant answer was not found.",
            StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(answer);
})
.RequirePermission(Permission.ViewObligations)
.WithName("GetAssistantAnswerForExpertReview");

api.MapGet("/assistant/expert-review-items", async (
    GuardedAssistantExperienceService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListExpertReviewQueueAsync(tenantContext.TenantId, cancellationToken)))
.RequirePermission(Permission.ViewObligations)
.WithName("ListAssistantExpertReviewItems");

api.MapGet("/assistant/outputs", async (
    bool? includeArchived, AiOutputReviewService service, ITenantContext tenantContext, ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(
        tenantContext.TenantId,
        includeArchived == true,
        AssistantAuthorization.AllowedWorkflowContexts(user),
        cancellationToken)))
.RequireAnyPermission(Permission.ViewObligations, Permission.ViewContracts, Permission.ViewEvidence, Permission.ViewCmmc,
    Permission.ViewSubcontractors, Permission.ViewReports)
.WithName("ListAiOutputs");

api.MapGet("/assistant/outputs/{answerId:guid}/reviews", async (
    Guid answerId, AiOutputReviewService service, GuardedAssistantExperienceService assistant,
    ITenantContext tenantContext, ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var answer = await assistant.GetAnswerAsync(answerId, tenantContext.TenantId, cancellationToken);
    if (answer is null || !AssistantAuthorization.CanAsk(user, answer.WorkflowContext))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "AI output was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    return Results.Ok(await service.HistoryAsync(answerId, tenantContext.TenantId, cancellationToken));
})
.RequireAnyPermission(Permission.ViewObligations, Permission.ViewContracts, Permission.ViewEvidence, Permission.ViewCmmc,
    Permission.ViewSubcontractors, Permission.ViewReports)
.WithName("ListAiOutputReviews");

api.MapPost("/assistant/outputs/{answerId:guid}/reviews", async (
    Guid answerId, AiOutputReviewDecisionRequest request, AiOutputReviewService service,
    GuardedAssistantExperienceService assistant, ITenantContext tenantContext, ClaimsPrincipal user,
    HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var answer = await assistant.GetAnswerAsync(answerId, tenantContext.TenantId, cancellationToken);
    if (answer is null || !AssistantAuthorization.CanAsk(user, answer.WorkflowContext))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "AI output was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    try
    {
        var result = await service.ReviewAsync(answerId, tenantContext.TenantId, request,
            tenantContext.UserId, cancellationToken);
        return result is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "AI output was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(result);
    }
    catch (AiOutputReviewValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] },
            title: "AI output review invalid", statusCode: StatusCodes.Status400BadRequest);
    }
    catch (AiOutputReviewConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "AI output changed", exception.Message,
            StatusCodes.Status409Conflict, "ai_output_conflict");
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("ReviewAiOutput");

api.MapGet("/assistant/outputs/export", async (
    bool? includeArchived, AiOutputReviewService service, ITenantContext tenantContext, ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ExportAsync(
        tenantContext.TenantId,
        includeArchived == true,
        AssistantAuthorization.AllowedWorkflowContexts(user),
        cancellationToken)))
.RequirePermission(Permission.ExportReports)
.WithName("ExportAiOutputs");

api.MapPost("/assistant/outputs/{answerId:guid}/deliverable-uses", async (
    Guid answerId, AiOutputUsageRequest request, AiOutputReviewService service,
    GuardedAssistantExperienceService assistant,
    ITenantContext tenantContext, ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    if (!AssistantAuthorization.CanLinkDeliverable(user, request.DeliverableType))
        return ApiProblemDetails.Create(httpContext, "Forbidden", "You do not have permission to link AI output to this deliverable type.",
            StatusCodes.Status403Forbidden, "forbidden");
    var answer = await assistant.GetAnswerAsync(answerId, tenantContext.TenantId, cancellationToken);
    if (answer is null || !AssistantAuthorization.CanAsk(user, answer.WorkflowContext))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "AI output was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    try
    {
        var usage = await service.LinkDeliverableAsync(answerId, tenantContext.TenantId, request,
            tenantContext.UserId, cancellationToken);
        return usage is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "AI output was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/assistant/outputs/{answerId}/deliverable-uses/{usage.Id}", usage);
    }
    catch (AiOutputReviewValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { [exception.Field] = [exception.Message] },
            title: "AI deliverable use invalid", statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequireAnyPermission(Permission.ManageReports, Permission.ManageObligations, Permission.ManageCmmc)
.WithName("LinkApprovedAiOutputToDeliverable");

api.MapPost("/assistant/answers/{answerId:guid}/actions", async (
    Guid answerId,
    AssistantDraftActionApiRequest request,
    GuardedAssistantExperienceService service,
    ITenantContext tenantContext,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!AssistantAuthorization.CanCreateAction(user, request.ActionType))
        return ApiProblemDetails.Create(httpContext, "Forbidden", "You do not have permission to create this assistant draft action.",
            StatusCodes.Status403Forbidden, "forbidden");
    try
    {
        var action = await service.CreateDraftActionAsync(
            new AssistantDraftActionRequest(answerId, request.ActionType, request.Title, request.Body),
            tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/assistant/answers/{answerId}/actions/{action.Id}", action);
    }
    catch (AssistantExperienceException exception) when (exception.IsNotFound)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "Assistant answer was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    }
    catch (AssistantExperienceException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(item => item.Key, item => item.Value),
            title: "Assistant action invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequireAnyPermission(Permission.ManageTasks, Permission.ManageEvidence, Permission.ManageObligations)
.WithName("CreateAssistantDraftAction");

api.MapPost("/assistant/answers/{answerId:guid}/feedback", async (
    Guid answerId,
    AssistantFeedbackApiRequest request,
    GuardedAssistantExperienceService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var feedback = await service.SubmitFeedbackAsync(
            new AssistantFeedbackRequest(answerId, request.FeedbackType, request.Reason),
            tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/assistant/answers/{answerId}/feedback/{feedback.Id}", feedback);
    }
    catch (AssistantExperienceException exception) when (exception.IsNotFound)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "Assistant answer was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    }
    catch (AssistantExperienceException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(item => item.Key, item => item.Value),
            title: "Assistant feedback invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequireAnyPermission(Permission.ViewObligations, Permission.ViewContracts, Permission.ViewEvidence, Permission.ViewCmmc,
    Permission.ViewSubcontractors, Permission.ViewReports)
.WithName("CreateAssistantFeedback");

api.MapPost("/assistant/answers/{answerId:guid}/expert-review", async (
    Guid answerId,
    AssistantExpertReviewApiRequest request,
    GuardedAssistantExperienceService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var escalation = await service.EscalateForExpertReviewAsync(
            new AssistantExpertReviewEscalationRequest(answerId, request.Reason),
            tenantContext.TenantId,
            tenantContext.UserId,
            cancellationToken);
        return escalation.Created
            ? Results.Created($"/api/expert-review-items/{escalation.ReviewItem.Id}", escalation)
            : Results.Ok(escalation);
    }
    catch (AssistantExperienceException exception) when (exception.IsNotFound)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "Assistant answer was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    }
    catch (AssistantExperienceException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(item => item.Key, item => item.Value),
            title: "Assistant escalation invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (ExpertReviewDuplicateException)
    {
        return ApiProblemDetails.Create(httpContext, "Review already routed",
            "An open expert review item already exists for this assistant answer. Refresh the queue and retry only after it is resolved.",
            StatusCodes.Status409Conflict, "expert_review_already_open");
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("EscalateAssistantAnswerForExpertReview");

if (app.Environment.IsDevelopment() &&
    builder.Configuration.GetValue("Security:DevelopmentTesting:Enabled", false) &&
    builder.Configuration.GetValue("Security:DevelopmentAuth:Enabled", false))
{
    api.MapGet("/development/testing-context", async (
        DevelopmentTestingContextService service,
        HttpContext httpContext,
        CancellationToken cancellationToken) =>
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await service.GetAsync(cancellationToken));
    })
    .AllowWithoutTenantMembership()
    .WithName("GetDevelopmentTestingContext");
}

currentUserApi.MapGet("/tenants", async (
    ClaimsPrincipal user,
    TenantWorkspaceSelectionService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid user identity",
            "The authenticated user identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_user_identity");
    }

    return Results.Ok(await service.ListAsync(userId, cancellationToken));
})
.WithName("ListCurrentUserTenantWorkspaces");

currentUserApi.MapPost("/tenant-selection", async (
    SelectTenantWorkspaceRequest request,
    ClaimsPrincipal user,
    TenantWorkspaceSelectionService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid user identity",
            "The authenticated user identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_user_identity");
    }

    try
    {
        return Results.Ok(await service.SelectAsync(userId, request, cancellationToken));
    }
    catch (TenantWorkspaceSelectionDeniedException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Tenant selection denied",
            exception.Message,
            StatusCodes.Status403Forbidden,
            "tenant_selection_denied");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenantId"] = [exception.Message]
        });
    }
})
.WithName("SelectCurrentUserTenantWorkspace");

api.MapGet("/me/access", (ClaimsPrincipal user, ITenantContext tenantContext) =>
{
    var roles = user
        .FindAll(ApiSecurityExtensions.RoleNameClaimType)
        .Concat(user.FindAll(ClaimTypes.Role))
        .Select(claim => claim.Value)
        .Where(roleName => !string.IsNullOrWhiteSpace(roleName))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
    var permissions = user
        .FindAll(ApiSecurityExtensions.PermissionClaimType)
        .Select(claim => claim.Value)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Order()
        .ToArray();

    return Results.Ok(new
    {
        tenantId = tenantContext.TenantId,
        userId = tenantContext.UserId,
        userEmail = tenantContext.UserEmail,
        roles,
        permissions,
        rolePermissionMatrix = RoleCatalog.PermissionsByRole.ToDictionary(
            role => role.Key,
            role => role.Value.Select(permission => permission.ToString()).Order().ToArray()),
        canApproveCuiReadiness = PlatformAuthorization.CanApproveCuiReadiness(user)
    });
})
.WithName("GetCurrentUserAccess");

api.MapGet("/notification-preferences", async (
    NotificationPreferenceService service,
    ITenantContext tenantContext,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    var roleName = user.FindFirstValue(ApiSecurityExtensions.RoleNameClaimType) ?? RoleCatalog.Contributor;
    return Results.Ok(await service.GetOrCreateAsync(
        tenantContext.TenantId,
        tenantContext.UserId,
        roleName,
        cancellationToken));
})
.RequirePermission(Permission.ViewTasks)
.WithName("GetNotificationPreferences");

api.MapPut("/notification-preferences", async (
    NotificationPreferenceUpdateRequest request,
    NotificationPreferenceService service,
    ITenantContext tenantContext,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    var roleName = user.FindFirstValue(ApiSecurityExtensions.RoleNameClaimType) ?? RoleCatalog.Contributor;
    return Results.Ok(await service.UpdateAsync(
        tenantContext.TenantId,
        tenantContext.UserId,
        roleName,
        request,
        cancellationToken));
})
.RequirePermission(Permission.ViewTasks)
.WithName("UpdateNotificationPreferences");

api.MapPost("/notifications/due-date-reminders", async (
    RunDueDateReminderRequest request,
    DueDateReminderService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.RunAsync(tenantContext.TenantId, tenantContext.UserId, request, cancellationToken)))
.RequirePermission(Permission.ManageTasks)
.WithName("RunDueDateReminders");

api.MapGet("/notifications", async (
    [FromServices] AssignmentNotificationService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentUserAsync(tenantContext.TenantId, tenantContext.UserId, cancellationToken)))
.WithName("ListNotifications");

api.MapPost("/notifications/{notificationId:guid}/read", async (
    Guid notificationId,
    [FromServices] AssignmentNotificationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var item = await service.MarkReadAsync(tenantContext.TenantId, tenantContext.UserId, notificationId, cancellationToken);
    return item is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Notification '{notificationId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(item);
})
.WithName("MarkNotificationRead");

api.MapGet("/compliance/overview", async (
    ComplianceOverviewService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    var correlationId = ApiCorrelation.Get(httpContext);
    try
    {
        var overview = await service.GetOverviewAsync(cancellationToken);
        logger.LogInformation(
            "Compliance overview returned for tenant {TenantId}. TraceId: {TraceId}. CorrelationId: {CorrelationId}.",
            tenantContext.TenantId,
            httpContext.TraceIdentifier,
            correlationId);
        return Results.Ok(overview);
    }
    catch (Exception exception) when (exception is not OperationCanceledException)
    {
        logger.LogError(
            "Compliance overview failed for tenant {TenantId}. TraceId: {TraceId}. CorrelationId: {CorrelationId}. ExceptionType: {ExceptionType}.",
            tenantContext.TenantId,
            httpContext.TraceIdentifier,
            correlationId,
            exception.GetType().Name);
        return ApiProblemDetails.Create(
            httpContext,
            "Compliance overview unavailable",
            "The compliance overview could not be loaded. Try again later or contact support with the correlation id.",
            StatusCodes.Status500InternalServerError,
            "compliance_overview_unavailable");
    }
})
.RequirePermission(Permission.ViewObligations)
.WithName("GetComplianceOverview");

api.MapGet("/company-profile", async (
    CompanyProfileService service,
    CancellationToken cancellationToken) =>
{
    var profile = await service.GetCurrentTenantProfileAsync(cancellationToken);
    return profile is null ? Results.NoContent() : Results.Ok(profile);
})
.RequirePermission(Permission.ViewCompanyProfile)
.WithName("GetCompanyProfile");

api.MapPut("/company-profile", async (
    UpsertCompanyProfileRequest request,
    CompanyProfileService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var profile = await service.SaveCurrentTenantProfileAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Ok(profile);
    }
    catch (CompanyProfileValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Company profile incomplete",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCompanyProfile)
.WithName("SaveCompanyProfile");

api.MapPost("/company-profile/sam-lookup/search", async (
    CompanyEntityLookupRequest request,
    CompanyEntityLookupService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.SearchAsync(request, cancellationToken));
    }
    catch (CompanyEntityLookupValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["query"] = [exception.Message]
        });
    }
    catch (CompanyEntityLookupUnavailableException exception)
    {
        return Results.Problem(
            title: "SAM.gov lookup unavailable",
            detail: exception.Message,
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
})
.RequirePermission(Permission.ViewCompanyProfile)
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("SearchCompanyProfileSamLookup");

api.MapPost("/company-profile/sam-lookup/apply", async (
    ApplyCompanyEntityLookupRequest request,
    CompanyEntityLookupService service,
    HttpContext httpContext,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ApplyAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (CompanyEntityLookupConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "SAM.gov data conflict",
            "SAM.gov data conflicts with existing profile values.",
            StatusCodes.Status409Conflict,
            "company_profile_sam_lookup_conflict",
            new Dictionary<string, object?>
            {
                ["conflicts"] = exception.Conflicts
            });
    }
})
.RequirePermission(Permission.ManageCompanyProfile)
.WithName("ApplyCompanyProfileSamLookup");

api.MapGet("/contracts", async (
    ContractService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ViewContracts)
.WithName("ListContracts");

api.MapGet("/contracts/{contractId:guid}", async (
    Guid contractId,
    ContractService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var contract = await service.FindCurrentTenantAsync(contractId, cancellationToken);
    return contract is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(contract);
})
.RequirePermission(Permission.ViewContracts)
.WithName("GetContractById");

api.MapGet("/contracts/{contractId:guid}/labor-applicabilities", async (
    Guid contractId, LaborApplicabilityService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var items = await service.ListForContractAsync(contractId, cancellationToken);
    return items is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", $"Contract '{contractId}' was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(items);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractLaborApplicabilities");

api.MapPost("/contracts/{contractId:guid}/labor-applicabilities", async (
    Guid contractId, LaborApplicabilityRequest request, LaborApplicabilityService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.RecordAsync(request with { ContractId = contractId }, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", $"Contract '{contractId}' was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/labor-applicabilities/{created.Id}", created);
    }
    catch (LaborApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value),
            title: "Labor applicability invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractLaborApplicability");

api.MapPut("/contracts/{contractId:guid}/labor-applicabilities/{applicabilityId:guid}", async (
    Guid contractId, Guid applicabilityId, LaborApplicabilityRequest request, LaborApplicabilityService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(contractId, applicabilityId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor applicability record was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (LaborApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value),
            title: "Labor applicability invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (LaborApplicabilityConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Labor applicability conflict", exception.Message,
            StatusCodes.Status409Conflict, "labor_applicability_conflict");
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractLaborApplicability");

api.MapPatch("/contracts/{contractId:guid}/labor-applicabilities/{applicabilityId:guid}/status", async (
    Guid contractId, Guid applicabilityId, UpdateLaborApplicabilityStatusRequest request, LaborApplicabilityService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = request.Status switch
        {
            LaborApplicabilityStatus.Active => await service.ActivateAsync(contractId, applicabilityId, tenantContext.UserId, cancellationToken),
            LaborApplicabilityStatus.Inactive => await service.DeactivateAsync(contractId, applicabilityId, tenantContext.UserId, cancellationToken),
            _ => throw new LaborApplicabilityValidationException("Status transitions support Active or Inactive only.")
        };
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor applicability record was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (LaborApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value),
            title: "Labor applicability status invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (LaborApplicabilityConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Labor applicability conflict", exception.Message,
            StatusCodes.Status409Conflict, "labor_applicability_conflict");
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractLaborApplicabilityStatus");

api.MapPost("/contracts/{contractId:guid}/labor-applicabilities/{applicabilityId:guid}/wage-determination/file", async (
    Guid contractId, Guid applicabilityId, LaborApplicabilityService laborService, EvidenceFileService evidenceFileService,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var applicability = await laborService.FindAsync(contractId, applicabilityId, cancellationToken);
        if (applicability is null)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The labor applicability record was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        if (!applicability.WageDeterminationEvidenceItemId.HasValue)
            throw new LaborApplicabilityValidationException(new Dictionary<string, string[]>
            {
                ["wageDeterminationEvidenceItemId"] = ["Link contract evidence before uploading a wage determination file."]
            });
        if (!httpContext.Request.HasFormContentType)
            throw new LaborApplicabilityValidationException(new Dictionary<string, string[]> { ["contentType"] = ["Wage determination upload requires multipart/form-data."] });

        var form = await httpContext.Request.ReadFormAsync(cancellationToken);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null)
            throw new LaborApplicabilityValidationException(new Dictionary<string, string[]> { ["file"] = ["A wage determination file is required."] });
        if (!Enum.TryParse<ContentClassification>(form["classification"], true, out var classification) || !Enum.IsDefined(classification))
            throw new LaborApplicabilityValidationException(new Dictionary<string, string[]> { ["classification"] = ["An explicit, valid classification is required."] });

        await using var stream = file.OpenReadStream();
        var uploaded = await evidenceFileService.UploadEvidenceFileAsync(
            applicability.WageDeterminationEvidenceItemId.Value,
            new EvidenceUploadFileRequest(file.FileName, file.ContentType, file.Length, stream,
                bool.TryParse(form["noCuiAttestation"], out var attestation) && attestation,
                bool.TryParse(form["containsPotentialCui"], out var potentialCui) && potentialCui,
                new ContentClassificationRequest(classification, Reason: form["classificationReason"].FirstOrDefault())),
            tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/evidence-items/{applicability.WageDeterminationEvidenceItemId}/download", uploaded);
    }
    catch (LaborApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value),
            title: "Wage determination upload invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (NoCuiAcknowledgementRequiredException exception)
    {
        return ApiProblemDetails.Create(httpContext, "No-CUI acknowledgement required", exception.Message,
            StatusCodes.Status428PreconditionRequired, "no_cui_acknowledgement_required");
    }
    catch (EvidenceItemNotFoundException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", exception.Message,
            StatusCodes.Status404NotFound, "resource_not_found");
    }
    catch (UploadGuardrailValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value),
            title: "Wage determination upload rejected", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MalwareScanRejectedException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["malwareScan"] = [exception.Message] },
            title: "Wage determination upload rejected", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MalwareScanUnavailableException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Malware scanner unavailable", exception.Message,
            StatusCodes.Status503ServiceUnavailable, "malware_scanner_unavailable");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["upload"] = [exception.Message] },
            title: "Wage determination upload rejected", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("UploadContractLaborWageDeterminationFile");

api.MapGet("/contracts/{contractId:guid}/labor-categories", async (
    Guid contractId, LaborClassificationService service, ITenantContext tenantContext, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCategoriesAsync(tenantContext.TenantId, contractId, cancellationToken)))
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractLaborCategories");

api.MapGet("/labor/dashboard", async (
    Guid? contractId, Guid? employeeId, Guid? laborCategoryId, string? location, string? status,
    DateOnly? dueFrom, DateOnly? dueTo, bool? missingEvidenceOnly, DateOnly? asOfDate,
    LaborComplianceReportService service, ClaimsPrincipal user, HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var includeSensitive = user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString());
        var dashboard = await service.GetDashboardAsync(new LaborDashboardQuery(
            contractId, employeeId, laborCategoryId, location, status, dueFrom, dueTo,
            missingEvidenceOnly ?? false, asOfDate), includeSensitive, cancellationToken);
        return dashboard is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor dashboard scope was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(dashboard);
    }
    catch (LaborComplianceReportException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborDashboard"] = [exception.Message] },
            title: "Labor dashboard filter invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewReports)
.WithName("GetLaborComplianceDashboard");

api.MapGet("/labor-classification/employees", async (
    LaborClassificationService service, ITenantContext tenantContext, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListEmployeesAsync(tenantContext.TenantId, cancellationToken)))
.RequirePermission(Permission.ViewSensitiveEmployeeData)
.WithName("ListLaborClassificationEmployees");

api.MapPost("/contracts/{contractId:guid}/labor-categories", async (
    Guid contractId, LaborCategoryRequest request, LaborClassificationService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateCategoryAsync(request with { ContractId = contractId }, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/contracts/{contractId}/labor-categories/{created.Id}", created);
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborCategory"] = [exception.Message] },
            title: "Labor category invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractLaborCategory");

api.MapPut("/contracts/{contractId:guid}/labor-categories/{categoryId:guid}", async (
    Guid contractId, Guid categoryId, LaborCategoryRequest request, LaborClassificationService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateCategoryAsync(categoryId, request with { ContractId = contractId }, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor category was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborCategory"] = [exception.Message] },
            title: "Labor category invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractLaborCategory");

api.MapPost("/contracts/{contractId:guid}/labor-categories/{categoryId:guid}/deactivate", async (
    Guid contractId, Guid categoryId, LaborClassificationService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.DeactivateCategoryAsync(categoryId, contractId, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return updated is null || updated.ContractId != contractId
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor category was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborCategory"] = [exception.Message] },
            title: "Labor category invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("DeactivateContractLaborCategory");

api.MapGet("/contracts/{contractId:guid}/labor-assignments", async (
    Guid contractId, LaborClassificationService service, ITenantContext tenantContext, ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    var canViewSensitive = user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString());
    return Results.Ok(await service.ListAssignmentsAsync(tenantContext.TenantId, contractId, canViewSensitive, cancellationToken));
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractLaborAssignments");

api.MapGet("/contracts/{contractId:guid}/labor-assignments/{assignmentId:guid}", async (
    Guid contractId, Guid assignmentId, LaborClassificationService service, ITenantContext tenantContext,
    ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var canViewSensitive = user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString());
    var assignment = await service.ViewAssignmentAsync(assignmentId, tenantContext.TenantId, canViewSensitive, cancellationToken);
    return assignment is null || assignment.ContractId != contractId
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor assignment was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(assignment);
})
.RequirePermission(Permission.ViewContracts)
.WithName("GetContractLaborAssignment");

api.MapPost("/contracts/{contractId:guid}/labor-assignments", async (
    Guid contractId, LaborEmployeeAssignmentRequest request, LaborClassificationService service,
    ITenantContext tenantContext, ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAssignmentAsync(request with { ContractId = contractId }, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        var view = await service.ViewAssignmentAsync(created.Id, tenantContext.TenantId,
            user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString()), cancellationToken);
        return Results.Created($"/api/contracts/{contractId}/labor-assignments/{created.Id}", view);
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborAssignment"] = [exception.Message] },
            title: "Labor assignment invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractLaborAssignment");

api.MapPut("/contracts/{contractId:guid}/labor-assignments/{assignmentId:guid}", async (
    Guid contractId, Guid assignmentId, LaborEmployeeAssignmentRequest request, LaborClassificationService service,
    ITenantContext tenantContext, ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAssignmentAsync(assignmentId, request with { ContractId = contractId }, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        if (updated is null) return ApiProblemDetails.Create(httpContext, "Resource not found", "The labor assignment was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.ViewAssignmentAsync(updated.Id, tenantContext.TenantId,
            user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString()), cancellationToken));
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborAssignment"] = [exception.Message] },
            title: "Labor assignment invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (LaborClassificationConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Labor assignment conflict", exception.Message,
            StatusCodes.Status409Conflict, "labor_assignment_conflict");
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractLaborAssignment");

api.MapPost("/contracts/{contractId:guid}/labor-assignments/{assignmentId:guid}/deactivate", async (
    Guid contractId, Guid assignmentId, LaborClassificationService service, ITenantContext tenantContext,
    ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.DeactivateAssignmentAsync(assignmentId, contractId, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        if (updated is null || updated.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The labor assignment was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.ViewAssignmentAsync(updated.Id, tenantContext.TenantId,
            user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString()), cancellationToken));
    }
    catch (LaborClassificationConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Labor assignment conflict", exception.Message,
            StatusCodes.Status409Conflict, "labor_assignment_conflict");
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("DeactivateContractLaborAssignment");

api.MapPost("/contracts/{contractId:guid}/labor-assignments/{assignmentId:guid}/reclassify", async (
    Guid contractId, Guid assignmentId, LaborReclassificationRequest request, LaborClassificationService service,
    ITenantContext tenantContext, ClaimsPrincipal user, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ReclassifyAsync(assignmentId, request.NewCategoryId, request.Reason,
            contractId, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        if (updated is null || updated.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The labor assignment was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.ViewAssignmentAsync(updated.Id, tenantContext.TenantId,
            user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString()), cancellationToken));
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["reclassification"] = [exception.Message] },
            title: "Labor reclassification invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (LaborClassificationConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Labor assignment conflict", exception.Message,
            StatusCodes.Status409Conflict, "labor_assignment_conflict");
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("ReclassifyContractLaborAssignment");

api.MapPost("/contracts/{contractId:guid}/labor-assignments/{assignmentId:guid}/review", async (
    Guid contractId, Guid assignmentId, LaborClassificationReviewRequest request,
    LaborClassificationService service, ITenantContext tenantContext, ClaimsPrincipal user,
    HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ReviewAssignmentAsync(
            assignmentId, request, contractId, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        if (updated is null || updated.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The labor assignment was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.ViewAssignmentAsync(updated.Id, tenantContext.TenantId,
            user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString()), cancellationToken));
    }
    catch (LaborClassificationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["classificationReview"] = [exception.Message] },
            title: "Labor classification review invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("ReviewContractLaborAssignment");

api.MapGet("/contracts/{contractId:guid}/esrs-applicabilities", async (
    Guid contractId,
    EsrsApplicabilityService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var items = await service.ListForContractAsync(contractId, cancellationToken);
    return items is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", $"Contract '{contractId}' was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(items);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractEsrsApplicabilities");

api.MapPost("/contracts/{contractId:guid}/esrs-applicabilities", async (
    Guid contractId,
    EsrsApplicabilityRequest request,
    EsrsApplicabilityService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.ActivateAsync(request with { ContractId = contractId }, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", $"Contract '{contractId}' was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/esrs-applicabilities/{created.Id}", created);
    }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR applicability invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractEsrsApplicability");

api.MapPut("/contracts/{contractId:guid}/esrs-applicabilities/{applicabilityId:guid}", async (
    Guid contractId,
    Guid applicabilityId,
    EsrsApplicabilityRequest request,
    EsrsApplicabilityService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(applicabilityId, request with { ContractId = contractId }, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SAM.gov SPR applicability was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR applicability invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractEsrsApplicability");

api.MapPatch("/contracts/{contractId:guid}/esrs-applicabilities/{applicabilityId:guid}/status", async (
    Guid contractId,
    Guid applicabilityId,
    UpdateEsrsStatusRequest request,
    EsrsApplicabilityService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateStatusAsync(contractId, applicabilityId, request.Status, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SAM.gov SPR applicability was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR status invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractEsrsApplicabilityStatus");

api.MapGet("/esrs/schedule-templates", (int fiscalYear) =>
{
    try { return Results.Ok(EsrsApplicabilityService.GetDefaultSchedule(fiscalYear)); }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR schedule invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListEsrsScheduleTemplates");

api.MapGet("/contracts/{contractId:guid}/subcontracting-plan-reporting-applicabilities", async (
    Guid contractId, EsrsApplicabilityService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var items = await service.ListForContractAsync(contractId, cancellationToken);
    return items is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", $"Contract '{contractId}' was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(items);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractSubcontractingPlanReportingApplicabilities");

api.MapPost("/contracts/{contractId:guid}/subcontracting-plan-reporting-applicabilities", async (
    Guid contractId, EsrsApplicabilityRequest request, EsrsApplicabilityService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.ActivateAsync(request with { ContractId = contractId }, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", $"Contract '{contractId}' was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/subcontracting-plan-reporting-applicabilities/{created.Id}", created);
    }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR applicability invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractSubcontractingPlanReportingApplicability");

api.MapPut("/contracts/{contractId:guid}/subcontracting-plan-reporting-applicabilities/{applicabilityId:guid}", async (
    Guid contractId, Guid applicabilityId, EsrsApplicabilityRequest request, EsrsApplicabilityService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(applicabilityId, request with { ContractId = contractId }, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SAM.gov SPR applicability was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR applicability invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractSubcontractingPlanReportingApplicability");

api.MapPatch("/contracts/{contractId:guid}/subcontracting-plan-reporting-applicabilities/{applicabilityId:guid}/status", async (
    Guid contractId, Guid applicabilityId, UpdateEsrsStatusRequest request, EsrsApplicabilityService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateStatusAsync(contractId, applicabilityId, request.Status, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SAM.gov SPR applicability was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR status invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractSubcontractingPlanReportingApplicabilityStatus");

api.MapGet("/subcontracting-plan-reports/schedule-templates", (int fiscalYear) =>
{
    try { return Results.Ok(EsrsApplicabilityService.GetDefaultSchedule(fiscalYear)); }
    catch (EsrsApplicabilityValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR schedule invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListSubcontractingPlanReportScheduleTemplates");

api.MapGet("/contracts/{contractId:guid}/esrs-report-data", async (
    Guid contractId,
    SubcontractingReportDataService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!await service.ContractExistsCurrentTenantAsync(contractId, cancellationToken))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "The contract was not found.", StatusCodes.Status404NotFound, "resource_not_found");
    return Results.Ok(await service.ListCurrentTenantAsync(new SubcontractingReportDataQuery(ContractId: contractId), cancellationToken));
})
.RequirePermission(Permission.ViewReports)
.WithName("ListContractEsrsReportData");

api.MapGet("/contracts/{contractId:guid}/esrs-report-data/{rowId:guid}", async (
    Guid contractId,
    Guid rowId,
    SubcontractingReportDataService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var row = await service.FindCurrentTenantAsync(rowId, cancellationToken);
    return row is null || row.ContractId != contractId
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(row);
})
.RequirePermission(Permission.ViewReports)
.WithName("GetContractEsrsReportData");

api.MapPost("/contracts/{contractId:guid}/esrs-report-data", async (
    Guid contractId,
    SubcontractingReportDataRowRequest request,
    SubcontractingReportDataService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (!await service.ContractExistsCurrentTenantAsync(contractId, cancellationToken))
            return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
        var created = await service.CreateAsync(request with { ContractId = contractId }, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/contracts/{contractId}/esrs-report-data/{created.Id}", created);
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "Subcontracting plan report data invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SubcontractingReportDataReferenceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("CreateContractEsrsReportData");

api.MapPut("/contracts/{contractId:guid}/esrs-report-data/{rowId:guid}", async (
    Guid contractId,
    Guid rowId,
    SubcontractingReportDataRowRequest request,
    SubcontractingReportDataService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var existing = await service.FindCurrentTenantAsync(rowId, cancellationToken);
        if (existing is null || existing.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.UpdateAsync(rowId, request with { ContractId = contractId }, tenantContext.UserId, cancellationToken));
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "Subcontracting plan report data invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SubcontractingReportDataReferenceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("UpdateContractEsrsReportData");

api.MapPatch("/contracts/{contractId:guid}/esrs-report-data/{rowId:guid}/review", async (
    Guid contractId,
    Guid rowId,
    SubcontractingReportDataReviewRequest request,
    SubcontractingReportDataService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var existing = await service.FindCurrentTenantAsync(rowId, cancellationToken);
        if (existing is null || existing.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.UpdateReviewStatusAsync(rowId, request, tenantContext.UserId, cancellationToken));
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "Subcontracting plan report data review invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("ReviewContractEsrsReportData");

api.MapGet("/esrs/report-data/import-template", () =>
{
    var template = SubcontractingReportDataService.GetImportTemplate();
    return Results.File(System.Text.Encoding.UTF8.GetBytes(template.CsvContent), "text/csv", template.FileName);
})
.RequirePermission(Permission.ViewReports)
.WithName("DownloadEsrsReportDataImportTemplate");

api.MapPost("/esrs/report-data/import", async (
    SubcontractingReportDataImportRequest request,
    SubcontractingReportDataService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await service.ImportCsvAsync(request.CsvContent, tenantContext.UserId, cancellationToken)); }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "Subcontracting plan report data import invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SubcontractingReportDataReferenceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("ImportEsrsReportData");

api.MapGet("/contracts/{contractId:guid}/esrs-report-data/package-eligibility", async (
    Guid contractId,
    EsrsReportType reportType,
    DateOnly periodStart,
    DateOnly periodEnd,
    SubcontractingReportDataService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!await service.ContractExistsCurrentTenantAsync(contractId, cancellationToken))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "The contract was not found.", StatusCodes.Status404NotFound, "resource_not_found");
    var rows = await service.ListCurrentTenantAsync(new SubcontractingReportDataQuery(contractId, reportType, periodStart, periodEnd), cancellationToken);
    var eligible = rows.Count(row => row.IsPackageEligible);
    return Results.Ok(new { eligible = rows.Count > 0 && eligible == rows.Count, eligibleRows = eligible, blockedRows = rows.Count - eligible });
})
.RequirePermission(Permission.ViewReports)
.WithName("GetEsrsReportDataPackageEligibility");

// Canonical SAM.gov Subcontracting Plan Reporting routes. Legacy /esrs routes remain available
// as compatibility aliases for existing clients and persisted identifiers.
api.MapGet("/contracts/{contractId:guid}/subcontracting-plan-report-data", async (
    Guid contractId, SubcontractingReportDataService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    if (!await service.ContractExistsCurrentTenantAsync(contractId, cancellationToken))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "The contract was not found.", StatusCodes.Status404NotFound, "resource_not_found");
    return Results.Ok(await service.ListCurrentTenantAsync(new SubcontractingReportDataQuery(ContractId: contractId), cancellationToken));
})
.RequirePermission(Permission.ViewReports)
.WithName("ListContractSubcontractingPlanReportData");

api.MapGet("/contracts/{contractId:guid}/subcontracting-plan-report-data/{rowId:guid}", async (
    Guid contractId, Guid rowId, SubcontractingReportDataService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var row = await service.FindCurrentTenantAsync(rowId, cancellationToken);
    return row is null || row.ContractId != contractId
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(row);
})
.RequirePermission(Permission.ViewReports)
.WithName("GetContractSubcontractingPlanReportData");

api.MapPost("/contracts/{contractId:guid}/subcontracting-plan-report-data", async (
    Guid contractId, SubcontractingReportDataRowRequest request, SubcontractingReportDataService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        if (!await service.ContractExistsCurrentTenantAsync(contractId, cancellationToken))
            return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
        var created = await service.CreateSprAsync(request with { ContractId = contractId }, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/contracts/{contractId}/subcontracting-plan-report-data/{created.Id}", created);
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR report data invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SubcontractingReportDataReferenceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("CreateContractSubcontractingPlanReportData");

api.MapPut("/contracts/{contractId:guid}/subcontracting-plan-report-data/{rowId:guid}", async (
    Guid contractId, Guid rowId, SubcontractingReportDataRowRequest request, SubcontractingReportDataService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var existing = await service.FindCurrentTenantAsync(rowId, cancellationToken);
        if (existing is null || existing.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.UpdateSprAsync(rowId, request with { ContractId = contractId }, tenantContext.UserId, cancellationToken));
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR report data invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SubcontractingReportDataReferenceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("UpdateContractSubcontractingPlanReportData");

api.MapPatch("/contracts/{contractId:guid}/subcontracting-plan-report-data/{rowId:guid}/review", async (
    Guid contractId, Guid rowId, SubcontractingReportDataReviewRequest request, SubcontractingReportDataService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var existing = await service.FindCurrentTenantAsync(rowId, cancellationToken);
        if (existing is null || existing.ContractId != contractId)
            return ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found");
        return Results.Ok(await service.UpdateReviewStatusAsync(rowId, request, tenantContext.UserId, cancellationToken));
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR report data review invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("ReviewContractSubcontractingPlanReportData");

api.MapGet("/subcontracting-plan-reports/report-data/import-template", async (
    SubcontractingReportDataService service, CancellationToken cancellationToken) =>
{
    var template = await service.GetSprImportTemplateAsync(cancellationToken);
    return Results.File(System.Text.Encoding.UTF8.GetBytes(template.CsvContent), "text/csv", template.FileName);
})
.RequirePermission(Permission.ViewReports)
.WithName("DownloadSubcontractingPlanReportDataImportTemplate");

api.MapPost("/subcontracting-plan-reports/report-data/import", async (
    SubcontractingReportDataImportRequest request, SubcontractingReportDataService service,
    ITenantContext tenantContext, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try { return Results.Ok(await service.ImportSprCsvAsync(request.CsvContent, tenantContext.UserId, cancellationToken)); }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value), title: "SAM.gov SPR report data import invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SubcontractingReportDataReferenceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "One or more linked records were not found.", StatusCodes.Status404NotFound, "resource_not_found");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("ImportSubcontractingPlanReportData");

api.MapGet("/contracts/{contractId:guid}/subcontracting-plan-report-data/package-eligibility", async (
    Guid contractId, EsrsReportType reportType, DateOnly periodStart, DateOnly periodEnd,
    SubcontractingReportDataService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    if (!await service.ContractExistsCurrentTenantAsync(contractId, cancellationToken))
        return ApiProblemDetails.Create(httpContext, "Resource not found", "The contract was not found.", StatusCodes.Status404NotFound, "resource_not_found");
    var rows = await service.ListCurrentTenantAsync(new SubcontractingReportDataQuery(contractId, reportType, periodStart, periodEnd), cancellationToken);
    var eligible = rows.Count(row => row.IsPackageEligible);
    return Results.Ok(new { eligible = rows.Count > 0 && eligible == rows.Count, eligibleRows = eligible, blockedRows = rows.Count - eligible });
})
.RequirePermission(Permission.ViewReports)
.WithName("GetSubcontractingPlanReportDataPackageEligibility");

api.MapGet("/subcontracting-plan-reports/schema-profiles/current", async (
    SubcontractingReportDataService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetCurrentSchemaProfileAsync(cancellationToken)))
.RequirePermission(Permission.ViewReports)
.WithName("GetCurrentSubcontractingPlanReportSchemaProfile");

api.MapGet("/subcontracting-plan-reports/report-data/remediation", async (
    Guid? contractId, EsrsReportType? reportType, DateOnly? periodStart, DateOnly? periodEnd,
    SubcontractingReportDataService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListRemediationAsync(
        new SubcontractingReportDataQuery(contractId, reportType, periodStart, periodEnd), cancellationToken)))
.RequirePermission(Permission.ViewReports)
.WithName("ListSubcontractingPlanReportDataRemediation");

api.MapGet("/contracts/{contractId:guid}/subcontracting-plan-report-data/{rowId:guid}/remediation-suggestions", async (
    Guid contractId, Guid rowId, SubcontractingReportDataService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var row = await service.FindCurrentTenantAsync(rowId, cancellationToken);
    if (row is null || row.ContractId != contractId)
        return ApiProblemDetails.Create(httpContext, "Resource not found", "The report data row was not found.", StatusCodes.Status404NotFound, "resource_not_found");
    return Results.Ok(await service.GetRemediationSuggestionAsync(rowId, cancellationToken));
})
.RequirePermission(Permission.ViewReports)
.WithName("GetSubcontractingPlanReportDataRemediationSuggestions");

api.MapGet("/subcontracting-plan-reports/packages", async (
    EsrsReportPackageService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(cancellationToken)))
.RequirePermission(Permission.ViewReports)
.WithName("ListSubcontractingPlanReportPackages");

api.MapGet("/subcontracting-plan-reports/packages/{packageId:guid}", async (
    Guid packageId, EsrsReportPackageService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var package = await service.FindAsync(packageId, cancellationToken);
    return package is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SPR preparation package was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(package);
})
.RequirePermission(Permission.ViewReports)
.WithName("GetSubcontractingPlanReportPackage");

api.MapPost("/subcontracting-plan-reports/packages", async (
    EsrsReportPackageGenerateRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.GenerateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/subcontracting-plan-reports/packages/{package.Id}", package);
    }
    catch (SubcontractingReportDataValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors.ToDictionary(x => x.Key, x => x.Value),
            title: "SAM.gov SPR preparation package invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (EsrsReportPackageConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "SPR package conflict", exception.Message,
            StatusCodes.Status409Conflict, "spr_package_conflict");
    }
    catch (EsrsReportPackageException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["package"] = [exception.Message] },
            title: "SAM.gov SPR preparation package invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("CreateSubcontractingPlanReportPackage");

api.MapPost("/subcontracting-plan-reports/packages/{packageId:guid}/approve", async (
    Guid packageId, EsrsReportPackageReviewRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
    await ReviewSprPackageAsync(packageId, request, service.ApproveAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageReports)
.WithName("ApproveSubcontractingPlanReportPackage");

api.MapPost("/subcontracting-plan-reports/packages/{packageId:guid}/begin-review", async (
    Guid packageId, EsrsReportPackageReviewRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
    await ReviewSprPackageAsync(packageId, request, service.BeginReviewAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageReports)
.WithName("BeginReviewSubcontractingPlanReportPackage");

api.MapPost("/subcontracting-plan-reports/packages/{packageId:guid}/supersede", async (
    Guid packageId, EsrsReportPackageReviewRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
    await ReviewSprPackageAsync(packageId, request, service.SupersedeAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageReports)
.WithName("SupersedeSubcontractingPlanReportPackage");

api.MapPost("/subcontracting-plan-reports/packages/{packageId:guid}/archive", async (
    Guid packageId, EsrsReportPackageReviewRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
    await ReviewSprPackageAsync(packageId, request, service.ArchiveAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageReports)
.WithName("ArchiveSubcontractingPlanReportPackage");

api.MapGet("/subcontracting-plan-reports/packages/{packageId:guid}/export", async (
    Guid packageId, SprPackageExportFormat format, EsrsReportPackageService service, ITenantContext tenantContext, HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!Enum.IsDefined(format))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Export format must be Html or Json."] },
            title: "SAM.gov SPR preparation package export invalid", statusCode: StatusCodes.Status400BadRequest);
    var export = await service.ExportAsync(packageId, format, tenantContext.UserId, cancellationToken);
    return export is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SPR preparation package was not found.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.File(System.Text.Encoding.UTF8.GetBytes(export.Content), export.ContentType, export.FileName);
})
.RequirePermission(Permission.ExportReports)
.WithName("ExportSubcontractingPlanReportPackage");

api.MapGet("/subcontracting-plan-reports/packages/{packageId:guid}/manual-submission-receipts", async (
    Guid packageId, EsrsReportPackageService service, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    if (await service.FindAsync(packageId, cancellationToken) is null)
        return ApiProblemDetails.Create(httpContext, "Resource not found", "The SPR preparation package was not found.", StatusCodes.Status404NotFound, "resource_not_found");
    return Results.Ok(await service.ListManualSubmissionReceiptsAsync(packageId, cancellationToken));
})
.RequirePermission(Permission.ViewReports)
.WithName("ListSubcontractingPlanReportManualSubmissionReceipts");

api.MapPost("/subcontracting-plan-reports/packages/{packageId:guid}/manual-submission-receipts", async (
    Guid packageId, SprManualSubmissionReceiptRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        var receipt = await service.RecordManualSubmissionReceiptAsync(packageId, request, tenantContext.UserId, cancellationToken);
        return receipt is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SPR preparation package was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/subcontracting-plan-reports/packages/{packageId}/manual-submission-receipts/{receipt.Id}", receipt);
    }
    catch (EsrsReportPackageException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["receipt"] = [exception.Message] },
            title: "Manual SAM.gov receipt invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("CreateSubcontractingPlanReportManualSubmissionReceipt");

api.MapGet("/subcontracting-plan-reports/submission-capability", (EsrsReportPackageService service) =>
    Results.Ok(service.GetSubmissionCapability()))
.RequirePermission(Permission.ViewReports)
.WithName("GetSubcontractingPlanReportSubmissionCapability");

api.MapPost("/subcontracting-plan-reports/packages/{packageId:guid}/submit", async (
    Guid packageId, SprSubmissionRequest request, EsrsReportPackageService service, ITenantContext tenantContext,
    HttpContext httpContext, CancellationToken cancellationToken) =>
{
    try
    {
        await service.SubmitAsync(packageId, request, tenantContext.UserId, cancellationToken);
        return Results.Accepted();
    }
    catch (SprSubmissionUnavailableException exception)
    {
        return ApiProblemDetails.Create(httpContext, "SAM.gov submission unavailable", exception.Message,
            StatusCodes.Status409Conflict, "spr_submission_unavailable");
    }
    catch (EsrsReportPackageConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "SPR package conflict", exception.Message,
            StatusCodes.Status409Conflict, "spr_package_conflict");
    }
    catch (EsrsReportPackageException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["submission"] = [exception.Message] },
            title: "SAM.gov submission request invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("SubmitSubcontractingPlanReportPackage");

api.MapGet("/contracts/{contractId:guid}/size-checks", async (
    Guid contractId,
    ContractSizeCheckService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var checks = await service.ListCurrentTenantAsync(contractId, cancellationToken);
    return checks is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(checks);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractSizeChecks");

api.MapPost("/contracts/{contractId:guid}/size-checks", async (
    Guid contractId,
    ContractSizeCheckRequest request,
    ContractSizeCheckService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var check = await service.RunCurrentTenantAsync(contractId, request, tenantContext.UserId, cancellationToken);
    return check is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(check);
})
.RequirePermission(Permission.ManageContracts)
.WithName("RunContractSizeCheck");

api.MapPost("/contracts", async (
    UpsertContractRequest request,
    ContractService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var contract = await service.CreateCurrentTenantAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/contracts/{contract.Id}", contract);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract record invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContract");

api.MapPut("/contracts/{contractId:guid}", async (
    Guid contractId,
    UpsertContractRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var contract = await service.UpdateCurrentTenantAsync(contractId, request, tenantContext.UserId, cancellationToken);
        return contract is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract '{contractId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(contract);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract record invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContract");

api.MapGet("/contracts/{contractId:guid}/documents", async (
    Guid contractId,
    ContractService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var documents = await service.ListDocumentsAsync(contractId, cancellationToken);
    return documents is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(documents);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractDocuments");

api.MapPost("/contracts/{contractId:guid}/documents", async (
    Guid contractId,
    ContractDocumentUploadRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var document = await service.CreateDocumentMetadataAsync(contractId, request, tenantContext.UserId, cancellationToken);
        return document is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract '{contractId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/documents/{document.Id}", document);
    }
    catch (NoCuiAcknowledgementRequiredException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "No-CUI acknowledgement required",
            exception.Message,
            StatusCodes.Status428PreconditionRequired,
            "no_cui_acknowledgement_required");
    }
    catch (UploadGuardrailValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract document upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractDocumentMetadata");

api.MapPost("/contracts/{contractId:guid}/documents/file", async (
    Guid contractId,
    ContractDocumentFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (!httpContext.Request.HasFormContentType)
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["contentType"] = ["Contract document upload requires multipart/form-data."]
                },
                title: "Contract document upload rejected",
                detail: "Contract document upload requires multipart/form-data.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var form = await httpContext.Request.ReadFormAsync(cancellationToken);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null)
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { ["file"] = ["A file is required."] },
                title: "Contract document upload rejected",
                detail: "A file is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!Enum.TryParse<ContractDocumentType>(form["documentType"], true, out var documentType))
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { ["documentType"] = ["A valid document type is required."] },
                title: "Contract document upload rejected",
                detail: "A valid document type is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!Enum.TryParse<ContentClassification>(form["classification"], true, out var classification) || !Enum.IsDefined(classification))
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { ["classification"] = ["A valid classification is required."] },
                title: "Contract document upload rejected",
                detail: "A valid classification is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var noCuiAttestation = bool.TryParse(form["noCuiAttestation"], out var attestation) && attestation;
        var containsPotentialCui = bool.TryParse(form["containsPotentialCui"], out var potentialCui) && potentialCui;
        var classificationReason = form["classificationReason"].FirstOrDefault();
        await using var stream = file.OpenReadStream();
        var document = await service.UploadAsync(
            contractId,
            new ContractDocumentFileUploadRequest(
                documentType,
                file.FileName,
                file.ContentType,
                file.Length,
                stream,
                noCuiAttestation,
                containsPotentialCui,
                new ContentClassificationRequest(
                    classification,
                    ContentClassificationSource.UserSelected,
                    Reason: classificationReason)),
            tenantContext.UserId,
            cancellationToken);

        return document is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract '{contractId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/documents/{document.Id}", document);
    }
    catch (NoCuiAcknowledgementRequiredException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "No-CUI acknowledgement required",
            exception.Message,
            StatusCodes.Status428PreconditionRequired,
            "no_cui_acknowledgement_required");
    }
    catch (UploadGuardrailValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract document upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MalwareScanRejectedException exception)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["malwareScan"] = [exception.Message] },
            title: "Contract document upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MalwareScanUnavailableException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Malware scanner unavailable",
            exception.Message,
            StatusCodes.Status503ServiceUnavailable,
            "malware_scanner_unavailable");
    }
    catch (ContentClassificationValidationException exception)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["classification"] = [exception.Message] },
            title: "Contract document upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("UploadContractDocumentFile");

api.MapDelete("/contracts/{contractId:guid}/documents/{documentId:guid}", async (
    Guid contractId,
    Guid documentId,
    ContractDocumentFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var deleted = await service.DeleteAsync(contractId, documentId, tenantContext.UserId, cancellationToken);
    return deleted
        ? Results.NoContent()
        : ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract document '{documentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found");
})
.RequirePermission(Permission.ManageContracts)
.WithName("DeleteContractDocument");

api.MapPost("/contracts/{contractId:guid}/documents/{documentId:guid}/extraction-jobs", async (
    Guid contractId,
    Guid documentId,
    ClassifiedWorkflowRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var job = await service.StartExtractionJobAsync(contractId, documentId, tenantContext.UserId, cancellationToken, request.Classification);
        return job is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract document '{documentId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/documents/{documentId}/extraction-jobs/{job.Id}", job);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract document cannot be extracted",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("StartContractDocumentExtraction");

api.MapPost("/extraction-jobs/{extractionJobId:guid}/process", async (
    Guid extractionJobId,
    ContractService service,
    ITenantContext tenantContext,
    IHostEnvironment environment,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!environment.IsDevelopment())
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Extraction job '{extractionJobId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found");
    }

    var result = await service.ProcessExtractionJobAsync(extractionJobId, tenantContext.UserId, cancellationToken);
    return result is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Extraction job '{extractionJobId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(result);
})
.RequirePermission(Permission.ManageContracts)
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("ProcessExtractionJob");

api.MapGet("/contracts/{contractId:guid}/documents/{documentId:guid}/extraction-results", async (
    Guid contractId,
    Guid documentId,
    string? reviewStatus,
    ContractService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var results = await service.ListExtractionResultsAsync(contractId, documentId, reviewStatus, cancellationToken);
    return results is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract document '{documentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(results);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractDocumentExtractionResults");

api.MapPatch("/contracts/{contractId:guid}/documents/{documentId:guid}/clause-candidates/{candidateId:guid}", async (
    Guid contractId,
    Guid documentId,
    Guid candidateId,
    ClauseCandidateEditRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var candidate = await service.EditClauseCandidateAsync(contractId, documentId, candidateId, request, tenantContext.UserId, cancellationToken);
        return candidate is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Clause candidate '{candidateId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(candidate);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Clause candidate invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ReviewClauses)
.WithName("EditClauseCandidate");

api.MapPost("/contracts/{contractId:guid}/documents/{documentId:guid}/clause-candidates/{candidateId:guid}/accept", async (
    Guid contractId,
    Guid documentId,
    Guid candidateId,
    ClauseCandidateReviewRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var candidate = await service.AcceptClauseCandidateAsync(contractId, documentId, candidateId, request, tenantContext.UserId, cancellationToken);
        return candidate is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Clause candidate '{candidateId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(candidate);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Clause candidate review invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ReviewClauses)
.WithName("AcceptClauseCandidate");

api.MapPost("/contracts/{contractId:guid}/documents/{documentId:guid}/clause-candidates/{candidateId:guid}/reject", async (
    Guid contractId,
    Guid documentId,
    Guid candidateId,
    ClauseCandidateReviewRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var candidate = await service.RejectClauseCandidateAsync(contractId, documentId, candidateId, request, tenantContext.UserId, cancellationToken);
        return candidate is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Clause candidate '{candidateId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(candidate);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Clause candidate review invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ReviewClauses)
.WithName("RejectClauseCandidate");

api.MapPost("/contracts/{contractId:guid}/documents/{documentId:guid}/clause-candidates/{candidateId:guid}/needs-clarification", async (
    Guid contractId,
    Guid documentId,
    Guid candidateId,
    ClauseCandidateStateChangeRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var candidate = await service.MarkClauseCandidateNeedsClarificationAsync(contractId, documentId, candidateId, request, tenantContext.UserId, cancellationToken);
        return candidate is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Clause candidate '{candidateId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(candidate);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Clause candidate review invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ReviewClauses)
.WithName("MarkClauseCandidateNeedsClarification");

api.MapPost("/contracts/{contractId:guid}/documents/{documentId:guid}/clause-candidates/{candidateId:guid}/supersede", async (
    Guid contractId,
    Guid documentId,
    Guid candidateId,
    ClauseCandidateStateChangeRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var candidate = await service.SupersedeClauseCandidateAsync(contractId, documentId, candidateId, request, tenantContext.UserId, cancellationToken);
        return candidate is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Clause candidate '{candidateId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(candidate);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Clause candidate review invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ReviewClauses)
.WithName("SupersedeClauseCandidate");

api.MapGet("/contracts/{contractId:guid}/deliverables", async (
    Guid contractId,
    ContractService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var deliverables = await service.ListDeliverablesAsync(contractId, cancellationToken);
    return deliverables is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(deliverables);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractDeliverables");

api.MapPost("/contracts/{contractId:guid}/deliverables", async (
    Guid contractId,
    UpsertContractDeliverableRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var deliverable = await service.CreateDeliverableAsync(contractId, request, tenantContext.UserId, cancellationToken);
        return deliverable is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract '{contractId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/deliverables/{deliverable.Id}", deliverable);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract deliverable invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("CreateContractDeliverable");

api.MapPut("/contracts/{contractId:guid}/deliverables/{deliverableId:guid}", async (
    Guid contractId,
    Guid deliverableId,
    UpsertContractDeliverableRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var deliverable = await service.UpdateDeliverableAsync(contractId, deliverableId, request, tenantContext.UserId, cancellationToken);
        return deliverable is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract deliverable '{deliverableId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(deliverable);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract deliverable invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("UpdateContractDeliverable");

api.MapPost("/contracts/{contractId:guid}/deliverables/{deliverableId:guid}/archive-duplicate", async (
    Guid contractId,
    Guid deliverableId,
    ArchiveDuplicateDeliverableRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var deliverable = await service.ArchiveDuplicateDeliverableAsync(
            contractId, deliverableId, request.RetainedDeliverableId, tenantContext.UserId, cancellationToken);
        return deliverable is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "An active deliverable was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(deliverable);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract deliverable invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("ArchiveDuplicateContractDeliverable");

api.MapPost("/contracts/{contractId:guid}/deliverables/{deliverableId:guid}/archive", async (
    Guid contractId,
    Guid deliverableId,
    ArchiveContractDeliverableRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var deliverable = await service.ArchiveDeliverableAsync(
            contractId, deliverableId, request, tenantContext.UserId, cancellationToken);
        return deliverable is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "An active deliverable was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(deliverable);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract deliverable invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("ArchiveContractDeliverable");

api.MapGet("/contracts/{contractId:guid}/clauses", async (
    Guid contractId,
    ContractService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var clauses = await service.ListClausesAsync(contractId, cancellationToken);
    return clauses is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(clauses);
})
.RequirePermission(Permission.ViewContracts)
.WithName("ListContractClauses");

api.MapPost("/contracts/{contractId:guid}/clauses", async (
    Guid contractId,
    AttachContractClauseRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var clause = await service.AttachClauseAsync(contractId, request, tenantContext.UserId, cancellationToken);
        return clause is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract '{contractId}' or published clause reference '{request.ClauseLibraryId}' was not found. Choose a published clause or enter a citation such as 'FAR 52.204-27'.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/contracts/{contractId}/clauses/{clause.Id}", clause);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract clause attachment invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("AttachContractClause");

api.MapDelete("/contracts/{contractId:guid}/clauses/{contractClauseId:guid}", async (
    Guid contractId,
    Guid contractClauseId,
    [FromBody] RemoveContractClauseRequest request,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var clause = await service.RemoveClauseAsync(contractId, contractClauseId, request, tenantContext.UserId, cancellationToken);
        return clause is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract clause '{contractClauseId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(clause);
    }
    catch (ContractValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Contract clause removal invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageContracts)
.WithName("RemoveContractClause");

api.MapPost("/contracts/{contractId:guid}/clauses/{contractClauseId:guid}/obligations/generate", async (
    Guid contractId,
    Guid contractClauseId,
    ContractService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var generated = await service.GenerateObligationsForClauseAsync(contractId, contractClauseId, tenantContext.UserId, cancellationToken);
    return generated is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract clause '{contractClauseId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(generated);
})
.RequirePermission(Permission.ManageContracts)
.WithName("GenerateContractClauseObligations");

api.MapGet("/contracts/{contractId:guid}/obligations", async (
    Guid contractId,
    IContractObligationMatrixRepository repository,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var rows = await repository.ListCurrentTenantAsync(contractId, cancellationToken);
    return rows is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(rows);
})
.RequirePermission(Permission.ViewObligations)
.WithName("ListContractObligationMatrix");

api.MapGet("/contracts/{contractId:guid}/obligations/export", async (
    Guid contractId,
    IContractObligationMatrixRepository repository,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var export = await repository.ExportCurrentTenantAsync(contractId, cancellationToken);
    return export is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract '{contractId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(export);
})
.RequirePermission(Permission.ViewObligations)
.WithName("ExportContractObligationMatrix");

api.MapGet("/clauses", async (
    string? query,
    string? category,
    string? sourceFamily,
    string? obligationArea,
    bool? requiresFlowDown,
    bool? includeDrafts,
    ClauseLibraryService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var canReviewContent = httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ManageObligations.ToString()) ||
            httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ReviewClauses.ToString());
        return Results.Ok(await service.SearchAsync(
            new ClauseLibrarySearchRequest(
                query,
                category,
                tenantContext.TenantId,
                sourceFamily,
                obligationArea,
                requiresFlowDown,
                includeDrafts == true && canReviewContent),
            cancellationToken));
    }
    catch (ClauseLibrarySearchValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["category"] = [exception.Message]
        },
        title: "Clause search invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewContracts)
.WithName("SearchClauseLibrary");

api.MapGet("/clauses/{clauseId}", async (
    string clauseId,
    ClauseLibraryService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var detail = await service.FindDetailAsync(clauseId, tenantContext.TenantId, cancellationToken);
    return detail is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Clause '{clauseId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(detail);
})
.RequirePermission(Permission.ViewContracts)
.WithName("GetClauseLibraryDetail");

api.MapPatch("/clauses/{clauseId}/review-state", async (
    string clauseId,
    ChangeComplianceContentReviewStateRequest request,
    ComplianceContentReviewService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ChangeClauseStateAsync(clauseId, request, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Clause '{clauseId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (ComplianceContentReviewException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["reviewState"] = [exception.Message]
        },
        title: "Clause review state invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("ChangeClauseReviewState");

api.MapGet("/contract-obligations", async (
    Guid? contractId,
    Gccs.Domain.Compliance.RiskLevel? riskLevel,
    string? owner,
    Gccs.Domain.Compliance.ComplianceTaskStatus? status,
    string? module,
    string? dueDate,
    string? source,
    IObligationDashboardRepository repository,
    CancellationToken cancellationToken) =>
    Results.Ok(await repository.ListCurrentTenantAsync(
        new ObligationDashboardQuery(contractId, riskLevel, owner, status, module, dueDate, source),
        cancellationToken)))
.RequirePermission(Permission.ViewObligations)
.WithName("ListContractObligationDashboard");

api.MapGet("/contract-obligations/{contractClauseId:guid}/{obligationId}", async (
    Guid contractClauseId,
    string obligationId,
    ObligationDetailService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var detail = await service.FindCurrentTenantAsync(contractClauseId, obligationId, cancellationToken);
    return detail is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract obligation '{obligationId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(detail);
})
.RequirePermission(Permission.ViewObligations)
.WithName("GetContractObligationDetail");

api.MapGet("/contract-obligations/assignment-candidates", async (
    ObligationDetailService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAssignmentCandidatesAsync(cancellationToken)))
.RequirePermission(Permission.ManageObligations)
.WithName("ListContractObligationAssignmentCandidates");

api.MapPatch("/contract-obligations/{contractClauseId:guid}/{obligationId}/status", async (
    Guid contractClauseId,
    string obligationId,
    UpdateContractObligationStatusRequest request,
    ObligationDetailService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var detail = await service.UpdateStatusAsync(contractClauseId, obligationId, request.Status, tenantContext.UserId, cancellationToken);
    return detail is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Contract obligation '{obligationId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(detail);
})
.RequirePermission(Permission.ManageObligations)
.WithName("UpdateContractObligationStatus");

api.MapPatch("/contract-obligations/{contractClauseId:guid}/{obligationId}/owner", async (
    Guid contractClauseId,
    string obligationId,
    AssignContractObligationOwnerRequest request,
    ObligationDetailService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var detail = await service.AssignOwnerAsync(contractClauseId, obligationId, request, tenantContext.UserId, cancellationToken);
        return detail is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Contract obligation '{obligationId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(detail);
    }
    catch (ObligationAssignmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["owner"] = [exception.Message]
        },
        title: "Obligation assignment invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("AssignContractObligationOwner");

api.MapGet("/applicability-facts", async (
    Guid? contractId,
    Guid? clauseId,
    Guid? subcontractorId,
    ApplicabilityFactService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(
        new ApplicabilityFactQuery(tenantContext.TenantId, contractId, clauseId, subcontractorId),
        cancellationToken)))
.RequirePermission(Permission.ViewObligations)
.WithName("ListApplicabilityFacts");

api.MapGet("/obligations", async (IObligationRepository repository, CancellationToken cancellationToken) =>
    Results.Ok(await repository.ListAsync(cancellationToken)))
.RequirePermission(Permission.ViewObligations)
.WithName("ListObligations");

api.MapGet("/obligations/{id}", async (string id, IObligationRepository repository, HttpContext httpContext, CancellationToken cancellationToken) =>
{
    var obligation = await repository.FindByIdAsync(id, cancellationToken);
    return obligation is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Obligation '{id}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(obligation);
})
.RequirePermission(Permission.ViewObligations)
.WithName("GetObligationById");

api.MapGet("/suggested-obligations", async (
    string? reviewStatus,
    SuggestedObligationService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(reviewStatus, cancellationToken)))
.RequirePermission(Permission.ViewObligations)
.WithName("ListSuggestedObligations");

api.MapGet("/suggested-obligations/{suggestionId:guid}", async (
    Guid suggestionId,
    SuggestedObligationService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var suggestion = await service.FindAsync(suggestionId, cancellationToken);
    return suggestion is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Suggested obligation '{suggestionId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(suggestion);
})
.RequirePermission(Permission.ViewObligations)
.WithName("GetSuggestedObligationById");

api.MapPost("/suggested-obligations", async (
    CreateSuggestedObligationRequest request,
    SuggestedObligationService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var suggestion = await service.CreateAsync(request, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/suggested-obligations/{suggestion.Id}", suggestion);
    }
    catch (SuggestedObligationValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Suggested obligation invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("CreateSuggestedObligation");

api.MapPost("/suggested-obligations/{suggestionId:guid}/approve", async (
    Guid suggestionId,
    SuggestedObligationReviewRequest request,
    SuggestedObligationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ReviewSuggestedObligationAsync(
        suggestionId,
        request,
        service.ApproveAsync,
        tenantContext,
        httpContext,
        cancellationToken))
.RequirePermission(Permission.ManageObligations)
.WithName("ApproveSuggestedObligation");

api.MapPut("/suggested-obligations/{suggestionId:guid}", async (
    Guid suggestionId,
    ReviseSuggestedObligationRequest request,
    SuggestedObligationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var suggestion = await service.ReviseAsync(suggestionId, request, tenantContext.UserId, cancellationToken);
        return suggestion is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Suggested obligation '{suggestionId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(suggestion);
    }
    catch (SuggestedObligationValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Suggested obligation invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("ReviseSuggestedObligation");

api.MapPost("/suggested-obligations/{suggestionId:guid}/reject", async (
    Guid suggestionId,
    SuggestedObligationReviewRequest request,
    SuggestedObligationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ReviewSuggestedObligationAsync(
        suggestionId,
        request,
        service.RejectAsync,
        tenantContext,
        httpContext,
        cancellationToken))
.RequirePermission(Permission.ManageObligations)
.WithName("RejectSuggestedObligation");

api.MapPost("/suggested-obligations/{suggestionId:guid}/escalate", async (
    Guid suggestionId,
    SuggestedObligationReviewRequest request,
    SuggestedObligationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ReviewSuggestedObligationAsync(
        suggestionId,
        request,
        service.EscalateAsync,
        tenantContext,
        httpContext,
        cancellationToken))
.RequirePermission(Permission.ManageObligations)
.WithName("EscalateSuggestedObligation");

api.MapGet("/expert-review-items", async (
    string? status,
    string? sourceType,
    Guid? assignedExpertUserId,
    string? priority,
    ExpertReviewQueueService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(new ExpertReviewQueueQuery(status, sourceType, assignedExpertUserId, priority), cancellationToken)))
.RequirePermission(Permission.ViewObligations)
.WithName("ListExpertReviewItems");

api.MapPost("/expert-review-items", async (
    EscalateExpertReviewRequest request,
    ExpertReviewQueueService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var item = await service.EscalateAsync(request, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/expert-review-items/{item.Id}", item);
    }
    catch (ExpertReviewValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Expert review escalation invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (ExpertReviewSourceNotFoundException)
    {
        return ApiProblemDetails.Create(httpContext, "Resource not found", "Expert review source was not found.",
            StatusCodes.Status404NotFound, "resource_not_found");
    }
    catch (ExpertReviewDuplicateException)
    {
        return ApiProblemDetails.Create(httpContext, "Review already routed",
            "An open expert review item already exists for this source.",
            StatusCodes.Status409Conflict, "expert_review_already_open");
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("EscalateExpertReviewItem");

api.MapPost("/expert-review-items/{itemId:guid}/assign", async (
    Guid itemId,
    AssignExpertReviewRequest request,
    ExpertReviewQueueService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var item = await service.AssignAsync(itemId, request, tenantContext.UserId, cancellationToken);
        return item is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Open expert review item was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(item);
    }
    catch (ExpertReviewValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Expert review assignment invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("AssignExpertReviewItem");

api.MapPost("/expert-review-items/{itemId:guid}/resolve", async (
    Guid itemId,
    ResolveExpertReviewRequest request,
    ExpertReviewQueueService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var item = await service.ResolveAsync(itemId, request, tenantContext.UserId, cancellationToken);
        return item is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Expert review item '{itemId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(item);
    }
    catch (ExpertReviewValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Expert review resolution invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("ResolveExpertReviewItem");

api.MapGet("/reports/approved-evidence-packages", async (
    IReportRepository repository,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await repository.ListApprovedEvidencePackagesAsync(tenantContext.TenantId, cancellationToken)))
.RequirePermission(Permission.ViewReports)
.WithName("ListApprovedEvidencePackages");

api.MapGet("/reports/recent", async (
    int? limit,
    ReportHistoryService service,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ListAsync(limit, cancellationToken));
    }
    catch (ArgumentOutOfRangeException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["limit"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ViewReports)
.WithName("ListRecentReports");

api.MapGet("/reports/{reportId:guid}", async (
    Guid reportId,
    ReportHistoryService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var report = await service.GetAsync(reportId, cancellationToken);
    return report is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Report '{reportId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(report);
})
.RequirePermission(Permission.ViewReports)
.WithName("GetReportArtifact");

api.MapPost("/reports/{reportId:guid}/archive", async (
    Guid reportId,
    ReportLifecycleRequest request,
    ReportLifecycleService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var report = await service.ArchiveAsync(reportId, request, tenantContext.UserId, cancellationToken);
        return report is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Report '{reportId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(report);
    }
    catch (ReportLifecycleValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["reason"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ArchiveReports)
.WithName("ArchiveReport");

api.MapPost("/reports/{reportId:guid}/restore", async (
    Guid reportId,
    ReportLifecycleRequest request,
    ReportLifecycleService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var report = await service.RestoreAsync(reportId, request, tenantContext.UserId, cancellationToken);
        return report is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Report '{reportId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(report);
    }
    catch (ReportLifecycleValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["reason"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ArchiveReports)
.WithName("RestoreReport");

api.MapPost("/reports/{reportId:guid}/exports/pdf", async (
    Guid reportId,
    ReportExportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var export = await service.RequestPdfAsync(reportId, tenantContext.UserId, cancellationToken);
    return export is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Report '{reportId}' was not found or is not available for export.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Accepted($"/api/report-exports/{export.Id}", export);
})
.RequirePermission(Permission.ExportReports)
.WithName("RequestReportPdfExport");

api.MapGet("/report-exports/{exportId:guid}", async (
    Guid exportId,
    ReportExportService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var export = await service.GetAsync(exportId, cancellationToken);
    return export is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Report export '{exportId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(export);
})
.RequirePermission(Permission.ExportReports)
.WithName("GetReportPdfExport");

api.MapGet("/report-exports/{exportId:guid}/content", async (
    Guid exportId,
    ReportExportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var export = await service.GetAsync(exportId, cancellationToken);
    if (export is null)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Report export '{exportId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found");
    }

    if (export.Status != Gccs.Domain.Reports.ReportExportStatus.Ready)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Report export is not ready",
            "Wait for the PDF export to finish before opening or downloading it.",
            StatusCodes.Status409Conflict,
            "report_export_not_ready");
    }

    var stored = await service.OpenContentAsync(exportId, tenantContext.UserId, cancellationToken);
    return stored is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Report export unavailable",
            "The PDF export record exists, but its stored file is unavailable.",
            StatusCodes.Status503ServiceUnavailable,
            "report_export_storage_unavailable")
        : Results.Stream(
            stored.Content,
            contentType: stored.ContentType,
            fileDownloadName: export.FileName,
            enableRangeProcessing: true);
})
.RequirePermission(Permission.ExportReports)
.WithName("DownloadReportPdfExport");

api.MapGet("/reports/exports/{reportType}", async (
    string reportType,
    SimpleReportExportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var requiredPermission = SimpleReportExportAuthorization.RequiredPermission(reportType);
    if (requiredPermission is not null && !httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, requiredPermission.Value.ToString()))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Forbidden",
            $"Exporting '{reportType}' requires {requiredPermission} permission.",
            StatusCodes.Status403Forbidden,
            "forbidden");
    }

    try
    {
        var appliedFilters = httpContext.Request.QueryString.HasValue
            ? httpContext.Request.QueryString.Value!.TrimStart('?')
            : "none";
        var export = await service.ExportAsync(
            new SimpleReportExportRequest(reportType, appliedFilters),
            tenantContext.UserId,
            cancellationToken);

        return Results.File(export.Content, export.ContentType, export.FileName);
    }
    catch (SimpleReportExportValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["reportType"] = [exception.Message]
        },
        title: "Report export invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewReports)
.WithName("ExportSimpleReportCsv");

api.MapPost("/reports/evidence-packages", async (
    EvidencePackageGenerateRequest request,
    EvidencePackageReportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (request.Classification is null)
        throw new ContentClassificationValidationException("Explicit report classification is required.");
    if ((request.ObligationIds.Count + request.ContractIds.Count + request.ControlIds.Count + request.SubcontractorIds.Count) == 0)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["scope"] = ["Evidence package scope must include at least one obligation, contract, CMMC control, or subcontractor."]
        });
    }

    if (request.IncludeDraftOrRejectedEvidence &&
        !httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ApproveEvidence.ToString()))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Forbidden",
            "Including draft or rejected evidence requires evidence approval permission.",
            StatusCodes.Status403Forbidden,
            "forbidden");
    }

    var report = await service.GenerateAsync(
        request,
        tenantContext.UserId,
        request.IncludeDraftOrRejectedEvidence,
        cancellationToken, request.Classification);
    return Results.Created($"/api/reports/evidence-packages/{report.Id}", report);
})
.RequirePermission(Permission.ManageReports)
.WithName("GenerateEvidencePackage");

api.MapGet("/reports/evidence-packages/{reportId:guid}", async (
    Guid reportId,
    EvidencePackageReportService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var report = await service.GetAsync(reportId, cancellationToken);
    return report is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Evidence package '{reportId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(report);
})
.RequirePermission(Permission.ViewReports)
.WithName("GetEvidencePackage");

api.MapPost("/reports/compliance-status", async (
    ClassifiedWorkflowRequest request,
    ComplianceStatusReportService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    var report = await service.GenerateAsync(tenantContext.UserId, cancellationToken, request.Classification, request.AiOutputId);
    return Results.Created($"/api/reports/{report.Id}", report);
})
.RequirePermission(Permission.ManageReports)
.WithName("GenerateComplianceStatusReport");

api.MapPost("/reports/cmmc-readiness", async (
    Guid assessmentId,
    ClassifiedWorkflowRequest request,
    CmmcReadinessReportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var includeEvidenceLinks = httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewEvidence.ToString());
    var report = await service.GenerateAsync(assessmentId, tenantContext.UserId, includeEvidenceLinks, cancellationToken,
        request.Classification, request.AiOutputId);
    return report is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Created($"/api/reports/{report.Id}", report);
})
.RequirePermission(Permission.ManageReports)
.WithName("GenerateCmmcReadinessReport");

api.MapPost("/reports/sprs-readiness", async (
    Guid assessmentId,
    SprsReadinessReportRequest request,
    SprsReadinessReportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var report = await service.GenerateAsync(
            assessmentId,
            request,
            httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? string.Empty,
            tenantContext.UserId,
            cancellationToken);
        if (report is not null)
        {
            httpContext.Response.Headers["Idempotency-Replayed"] = report.IsReplay ? "true" : "false";
        }
        return report is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/reports/{report.Id}", report);
    }
    catch (Exception exception) when (exception is SprsReadinessReportException or SprsScoreCalculationException)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["sprsReadinessReport"] = [exception.Message] },
            title: "SPRS readiness report invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (SprsReadinessIdempotencyConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Idempotency conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "idempotency_conflict");
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("GenerateSprsReadinessReport");

api.MapPost("/reports/subcontractor-compliance", async (
    Guid? contractId,
    ClassifiedWorkflowRequest request,
    SubcontractorComplianceReportService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    var report = await service.GenerateAsync(contractId, tenantContext.UserId, cancellationToken, request.Classification, request.AiOutputId);
    return Results.Created($"/api/reports/{report.Id}", report);
})
.RequirePermission(Permission.ManageReports)
.WithName("GenerateSubcontractorComplianceReport");

api.MapPost("/reports/labor-compliance", async (
    LaborComplianceReportRequest request,
    LaborComplianceReportService service,
    ITenantContext tenantContext,
    ClaimsPrincipal user,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var includeSensitive = user.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewSensitiveEmployeeData.ToString());
        var report = await service.GenerateAsync(request, tenantContext.UserId, includeSensitive, cancellationToken);
        return report is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The labor report scope was not found.",
                StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/reports/{report.Id}", report);
    }
    catch (LaborComplianceReportException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["laborReport"] = [exception.Message] },
            title: "Labor report invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageReports)
.WithName("GenerateLaborComplianceReport");

api.MapGet("/subcontractors", async (
    string? status,
    bool? expiringInsuranceOnly,
    string? owner,
    SubcontractorService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(
        new SubcontractorListQuery(status, expiringInsuranceOnly ?? false, owner),
        cancellationToken)))
.RequirePermission(Permission.ViewSubcontractors)
.WithName("ListSubcontractors");

api.MapGet("/subcontractors/{subcontractorId:guid}", async (
    Guid subcontractorId,
    SubcontractorService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var subcontractor = await service.FindCurrentTenantAsync(subcontractorId, cancellationToken);
    return subcontractor is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Subcontractor '{subcontractorId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(subcontractor);
})
.RequirePermission(Permission.ViewSubcontractors)
.WithName("GetSubcontractor");

api.MapPost("/subcontractors", async (
    UpsertSubcontractorRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/subcontractors/{created.Id}", created);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["subcontractor"] = [exception.Message]
        },
        title: "Subcontractor invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("CreateSubcontractor");

api.MapPut("/subcontractors/{subcontractorId:guid}", async (
    Guid subcontractorId,
    UpsertSubcontractorRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(subcontractorId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Subcontractor '{subcontractorId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["subcontractor"] = [exception.Message]
        },
        title: "Subcontractor invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("UpdateSubcontractor");

api.MapPost("/subcontractors/{subcontractorId:guid}/sam-lookup/search", async (
    Guid subcontractorId,
    SubcontractorEntityLookupRequest request,
    SubcontractorService subcontractorService,
    SubcontractorEntityLookupService lookupService,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var subcontractor = await subcontractorService.FindCurrentTenantAsync(subcontractorId, cancellationToken);
    if (subcontractor is null)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Subcontractor '{subcontractorId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found");
    }

    try
    {
        return Results.Ok(await lookupService.SearchAsync(request, cancellationToken));
    }
    catch (SubcontractorEntityLookupValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["query"] = [exception.Message]
        });
    }
    catch (SubcontractorEntityLookupUnavailableException exception)
    {
        return Results.Problem(
            title: "SAM.gov lookup unavailable",
            detail: exception.Message,
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
})
.RequirePermission(Permission.ViewSubcontractors)
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("SearchSubcontractorSamLookup");

api.MapPost("/subcontractors/{subcontractorId:guid}/sam-lookup/apply", async (
    Guid subcontractorId,
    ApplySubcontractorEntityLookupRequest request,
    SubcontractorEntityLookupService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.ApplyAsync(subcontractorId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Subcontractor '{subcontractorId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("ApplySubcontractorSamLookup");

api.MapGet("/subcontractors/{subcontractorId:guid}/flow-downs", async (
    Guid subcontractorId,
    Guid? contractId,
    SubcontractorService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var flowDowns = await service.ListFlowDownsAsync(subcontractorId, contractId, cancellationToken);
    return flowDowns is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Subcontractor '{subcontractorId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(flowDowns);
})
.RequirePermission(Permission.ViewSubcontractors)
.WithName("ListSubcontractorFlowDowns");

api.MapPost("/subcontractors/{subcontractorId:guid}/flow-downs", async (
    Guid subcontractorId,
    UpsertSubcontractorFlowDownRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateFlowDownAsync(subcontractorId, request, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Subcontractor '{subcontractorId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/subcontractors/{subcontractorId}/flow-downs/{created.Id}", created);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["flowDown"] = [exception.Message]
        },
        title: "Flow-down invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("CreateSubcontractorFlowDown");

api.MapPut("/subcontractors/{subcontractorId:guid}/flow-downs/{flowDownId:guid}", async (
    Guid subcontractorId,
    Guid flowDownId,
    UpsertSubcontractorFlowDownRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateFlowDownAsync(subcontractorId, flowDownId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Flow-down '{flowDownId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["flowDown"] = [exception.Message]
        },
        title: "Flow-down invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("UpdateSubcontractorFlowDown");

api.MapGet("/subcontractors/{subcontractorId:guid}/supplier-obligations", async (
    Guid subcontractorId,
    Guid? contractId,
    SubcontractorService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var obligations = await service.ListSupplierObligationsAsync(subcontractorId, contractId, cancellationToken);
    return obligations is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Subcontractor '{subcontractorId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(obligations);
})
.RequirePermission(Permission.ViewSubcontractors)
.WithName("ListSubcontractorSupplierObligations");

api.MapGet("/contracts/{contractId:guid}/supplier-obligations", async (
    Guid contractId,
    SubcontractorService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListSupplierObligationsAsync(null, contractId, cancellationToken) ?? []))
.RequirePermission(Permission.ViewSubcontractors)
.WithName("ListContractSupplierObligations");

api.MapPost("/subcontractors/{subcontractorId:guid}/supplier-obligations", async (
    Guid subcontractorId,
    UpsertSupplierObligationRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateSupplierObligationAsync(subcontractorId, request, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Subcontractor '{subcontractorId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/subcontractors/{subcontractorId}/supplier-obligations/{created.Id}", created);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["supplierObligation"] = [exception.Message]
        },
        title: "Supplier obligation invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("CreateSupplierObligation");

api.MapPost("/subcontractors/{subcontractorId:guid}/supplier-obligations/bulk-from-flow-downs", async (
    Guid subcontractorId,
    BulkCreateSupplierObligationsRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.BulkCreateSupplierObligationsAsync(subcontractorId, request, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Subcontractor '{subcontractorId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(created);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["supplierObligation"] = [exception.Message]
        },
        title: "Supplier obligation invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("BulkCreateSupplierObligationsFromFlowDowns");

api.MapPut("/subcontractors/{subcontractorId:guid}/supplier-obligations/{supplierObligationId:guid}", async (
    Guid subcontractorId,
    Guid supplierObligationId,
    UpsertSupplierObligationRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateSupplierObligationAsync(subcontractorId, supplierObligationId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Supplier obligation '{supplierObligationId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["supplierObligation"] = [exception.Message]
        },
        title: "Supplier obligation invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("UpdateSupplierObligation");

api.MapGet("/subcontractors/{subcontractorId:guid}/evidence-requests", async (
    Guid subcontractorId,
    SubcontractorService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var requests = await service.ListEvidenceRequestsAsync(subcontractorId, cancellationToken);
    return requests is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Subcontractor '{subcontractorId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(requests);
})
.RequirePermission(Permission.ViewSubcontractors)
.WithName("ListSubcontractorEvidenceRequests");

api.MapPost("/subcontractors/{subcontractorId:guid}/evidence-requests", async (
    Guid subcontractorId,
    UpsertSubcontractorEvidenceRequestRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateEvidenceRequestAsync(subcontractorId, request, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Subcontractor '{subcontractorId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/subcontractors/{subcontractorId}/evidence-requests/{created.Id}", created);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceRequest"] = [exception.Message]
        },
        title: "Evidence request invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("CreateSubcontractorEvidenceRequest");

api.MapPut("/subcontractors/{subcontractorId:guid}/evidence-requests/{evidenceRequestId:guid}", async (
    Guid subcontractorId,
    Guid evidenceRequestId,
    UpsertSubcontractorEvidenceRequestRequest request,
    SubcontractorService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateEvidenceRequestAsync(subcontractorId, evidenceRequestId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Evidence request '{evidenceRequestId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (SubcontractorValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceRequest"] = [exception.Message]
        },
        title: "Evidence request invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageSubcontractors)
.WithName("UpdateSubcontractorEvidenceRequest");

api.MapGet("/policy-templates", async (
    bool? includeReviewStates,
    PolicyTemplateService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var canReviewTemplates = httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ManageObligations.ToString());
    return Results.Ok(await service.ListAsync(includeReviewStates == true && canReviewTemplates, cancellationToken));
})
.RequirePermission(Permission.ViewObligations)
.WithName("ListPolicyTemplates");

api.MapGet("/policy-templates/{templateId:guid}/versions", async (
    Guid templateId,
    PolicyTemplateService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListVersionsAsync(templateId, cancellationToken)))
.RequirePermission(Permission.ManageObligations)
.WithName("ListPolicyTemplateVersions");

api.MapPost("/policy-templates", async (
    UpsertPolicyTemplateRequest request,
    PolicyTemplateService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/policy-templates/{created.Id}", created);
    }
    catch (PolicyTemplateValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors,
            title: "Policy template invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("CreatePolicyTemplate");

api.MapPut("/policy-templates/{templateId:guid}/lifecycle", async (
    Guid templateId,
    ChangePolicyTemplateLifecycleRequest request,
    PolicyTemplateService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ChangeLifecycleAsync(templateId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Policy template '{templateId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (PolicyTemplateValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors,
            title: "Policy template invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("ChangePolicyTemplateLifecycle");

api.MapPost("/policy-templates/{templateId:guid}/generate", async (
    Guid templateId,
    GenerateDraftPolicyRequest request,
    PolicyTemplateService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var generated = await service.GenerateDraftPolicyAsync(templateId, request, tenantContext.UserId, cancellationToken);
    return generated is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Approved policy template '{templateId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Created($"/api/generated-policies/{generated.Id}", generated);
})
.RequirePermission(Permission.ManageEvidence)
.WithName("GenerateDraftPolicyFromTemplate");

api.MapGet("/generated-policies/{policyId:guid}", async (
    Guid policyId,
    PolicyTemplateService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var policy = await service.FindGeneratedPolicyAsync(policyId, cancellationToken);
    return policy is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Generated policy '{policyId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(policy);
})
.RequirePermission(Permission.ViewEvidence)
.WithName("GetGeneratedPolicy");

api.MapPut("/generated-policies/{policyId:guid}", async (
    Guid policyId,
    UpdateGeneratedPolicyRequest request,
    PolicyTemplateService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.UpdateGeneratedPolicyAsync(policyId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Generated policy '{policyId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageEvidence)
.WithName("UpdateGeneratedPolicy");

api.MapPut("/generated-policies/{policyId:guid}/review", async (
    Guid policyId,
    PolicyApprovalRequest request,
    PolicyTemplateService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ReviewGeneratedPolicyAsync(policyId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Generated policy '{policyId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (PolicyTemplateValidationException exception)
    {
        return Results.ValidationProblem(exception.Errors, title: "Generated policy invalid", detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ApproveEvidence)
.WithName("ReviewGeneratedPolicy");

api.MapGet("/generated-policies/{policyId:guid}/revisions", async (
    Guid policyId,
    PolicyTemplateService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListPolicyRevisionsAsync(policyId, cancellationToken)))
.RequirePermission(Permission.ViewEvidence)
.WithName("ListGeneratedPolicyRevisions");

api.MapGet("/tasks", async (
    ComplianceTaskService service,
    TaskCompatibilityTelemetry compatibilityTelemetry,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    compatibilityTelemetry.RecordLegacyListRequest();
    httpContext.Response.Headers["Deprecation"] = "true";
    httpContext.Response.Headers.Append("Link", "</api/tasks/search>; rel=successor-version");
    return Results.Ok(await service.ListCurrentTenantAsync(cancellationToken));
})
.RequirePermission(Permission.ViewTasks)
.WithName("ListComplianceTasks");

api.MapGet("/tasks/search", async (
    string? status,
    Guid? ownerUserId,
    DateOnly? dueFrom,
    DateOnly? dueTo,
    int? page,
    int? pageSize,
    string? cursor,
    ComplianceTaskSearchService service,
    TaskCompatibilityTelemetry compatibilityTelemetry,
    CancellationToken cancellationToken) =>
{
    try
    {
        compatibilityTelemetry.RecordStatusInput(status, "search");
        return Results.Ok(await service.SearchCurrentTenantAsync(
            new ComplianceTaskSearchQuery(
                status,
                ownerUserId,
                dueFrom,
                dueTo,
                page ?? 1,
                pageSize ?? 25,
                cursor,
                page.HasValue),
            cancellationToken));
    }
    catch (ComplianceTaskSearchValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["query"] = [exception.Message]
        },
        title: "Task search invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewTasks)
.WithName("SearchComplianceTasks");

api.MapGet("/tasks/{taskId:guid}", async (
    Guid taskId,
    ComplianceTaskService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var task = await service.FindCurrentTenantAsync(taskId, cancellationToken);
    return task is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Task '{taskId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(task);
})
.RequirePermission(Permission.ViewTasks)
.WithName("GetComplianceTask");

api.MapGet("/compliance/checklist-templates", async (
    ComplianceChecklistService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListTemplatesAsync(cancellationToken)))
.RequirePermission(Permission.ViewTasks)
.WithName("ListComplianceChecklistTemplates");

api.MapGet("/compliance/checklists", async (
    ComplianceChecklistService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ViewTasks)
.WithName("ListComplianceChecklists");

api.MapPost("/compliance/checklists", async (
    CreateComplianceChecklistInstanceRequest request,
    ComplianceChecklistService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var checklist = await service.CreateCurrentTenantAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/compliance/checklists/{checklist?.Id}", checklist);
    }
    catch (ComplianceChecklistValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["checklist"] = [exception.Message]
        },
        title: "Checklist invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageTasks)
.WithName("CreateComplianceChecklist");

api.MapPut("/compliance/checklists/{checklistId:guid}/items/{itemId:guid}", async (
    Guid checklistId,
    Guid itemId,
    UpdateComplianceChecklistItemRequest request,
    ComplianceChecklistService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var checklist = await service.UpdateItemCurrentTenantAsync(checklistId, itemId, request, tenantContext.UserId, cancellationToken);
        return checklist is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Checklist item was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(checklist);
    }
    catch (ComplianceChecklistValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["checklistItem"] = [exception.Message]
        },
        title: "Checklist item invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageTasks)
.WithName("UpdateComplianceChecklistItem");

api.MapPost("/tasks", async (
    CreateComplianceTaskRequest request,
    ComplianceTaskService service,
    TaskCompatibilityTelemetry compatibilityTelemetry,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        compatibilityTelemetry.RecordStatusInput(request.Status, "create");
        var task = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/tasks/{task.Id}", task);
    }
    catch (ComplianceTaskValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["task"] = [exception.Message]
        },
        title: "Task invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageTasks)
.WithName("CreateComplianceTask");

api.MapPatch("/tasks/{taskId:guid}", async (
    Guid taskId,
    UpdateComplianceTaskRequest request,
    ComplianceTaskService service,
    TaskCompatibilityTelemetry compatibilityTelemetry,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        compatibilityTelemetry.RecordStatusInput(request.Status, "update");
        var task = await service.UpdateAsync(taskId, request, tenantContext.UserId, cancellationToken);
        return task is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Task '{taskId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(task);
    }
    catch (ComplianceTaskValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["task"] = [exception.Message]
        },
        title: "Task invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageTasks)
.WithName("UpdateComplianceTask");

api.MapPost("/tasks/renewals/generate", async (
    GenerateRenewalTasksRequest request,
    RenewalGenerationService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.GenerateAsync(request, tenantContext.UserId, tenantContext.TenantId, cancellationToken));
    }
    catch (ComplianceTaskValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["leadTimeDays"] = [exception.Message]
        },
        title: "Renewal generation invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageTasks)
.WithName("GenerateRenewalTasks");

api.MapGet("/calendar/events", async (
    DateOnly from,
    DateOnly? to,
    string? owner,
    string? status,
    Gccs.Domain.Compliance.RiskLevel? risk,
    Guid? contractId,
    string? module,
    ICalendarRepository repository,
    CancellationToken cancellationToken) =>
    Results.Ok(await repository.ListCurrentTenantAsync(
        new CalendarEventQuery(from, to, owner, status, risk, contractId, module),
        cancellationToken)))
.RequirePermission(Permission.ViewTasks)
.WithName("ListCalendarEvents");

api.MapGet("/audit-logs", async (
    AuditLogService service,
    int? page,
    int? pageSize,
    Guid? actorUserId,
    string? action,
    string? eventType,
    string? classification,
    string? mode,
    string? result,
    string? entityType,
    DateTimeOffset? from,
    DateTimeOffset? to,
    CancellationToken cancellationToken) =>
{
    try
    {
        var request = new AuditLogQueryRequest(
            page ?? 1,
            pageSize ?? 25,
            actorUserId,
            action,
            eventType,
            classification,
            mode,
            result,
            entityType,
            from,
            to);

        return Results.Ok(await service.ListCurrentTenantAsync(request, cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["auditLogQuery"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ViewAuditLog)
.WithName("ListAuditLogs");

api.MapGet("/audit-logs/entity-types", async (
    AuditLogService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListEntityTypesCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ViewAuditLog)
.WithName("ListAuditLogEntityTypes");

api.MapPost("/audit-logs/cui-export", async (
    CuiAuditExportRequest request,
    CuiAuditExportService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ExportAsync(tenantContext.TenantId, tenantContext.UserId, request, cancellationToken));
    }
    catch (CuiAuditExportLimitException exception)
    {
        return ApiProblemDetails.Create(httpContext, "Audit export too large", exception.Message,
            StatusCodes.Status413PayloadTooLarge, "audit_export_too_large");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["filters"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ViewAuditLog)
.WithName("ExportCuiAuditLogs");

api.MapMethods("/audit-logs/{auditLogEntryId:guid}", [HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete], (
    Guid auditLogEntryId,
    HttpContext httpContext) =>
    ApiProblemDetails.Create(
        httpContext,
        "Audit events are append-only",
        $"Audit log entry '{auditLogEntryId}' cannot be updated or deleted through application APIs.",
        StatusCodes.Status405MethodNotAllowed,
        "audit_log_append_only"))
.RequirePermission(Permission.ViewAuditLog)
.WithName("RejectAuditLogMutation");

api.MapGet("/no-cui-acknowledgement", async (
    NoCuiAcknowledgementStatusService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.GetCurrentStatusAsync(cancellationToken)))
.RequireAnyPermission(Permission.ViewContracts, Permission.ManageContracts, Permission.ViewEvidence, Permission.ManageEvidence)
.WithName("GetNoCuiAcknowledgementStatus");

api.MapPost("/no-cui-acknowledgement", async (
    AcknowledgeNoCuiRequest request,
    NoCuiAcknowledgementService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.AcknowledgeAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["noCuiAcknowledgement"] = [exception.Message]
        });
    }
})
.RequireAnyPermission(Permission.ManageContracts, Permission.ManageEvidence)
.WithName("AcknowledgeNoCuiNotice");

api.MapGet("/evidence-items", async (
    string? tag,
    EvidenceMetadataService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(new EvidenceMetadataQuery(tag), cancellationToken)))
.RequirePermission(Permission.ViewEvidence)
.WithName("ListEvidenceItems");

api.MapPost("/evidence-items", async (
    UpsertEvidenceMetadataRequest request,
    EvidenceMetadataService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/evidence-items/{created.Id}", created);
    }
    catch (EvidenceMetadataValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceMetadata"] = [exception.Message]
        },
        title: "Evidence metadata invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithName("CreateEvidenceItem");

api.MapGet("/evidence-items/{evidenceItemId:guid}", async (
    Guid evidenceItemId,
    EvidenceMetadataService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var evidence = await service.FindCurrentTenantAsync(evidenceItemId, cancellationToken);
    return evidence is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Evidence item '{evidenceItemId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(evidence);
})
.RequirePermission(Permission.ViewEvidence)
.WithName("GetEvidenceItem");

api.MapPut("/evidence-items/{evidenceItemId:guid}", async (
    Guid evidenceItemId,
    UpsertEvidenceMetadataRequest request,
    EvidenceMetadataService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(evidenceItemId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Evidence item '{evidenceItemId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EvidenceMetadataValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceMetadata"] = [exception.Message]
        },
        title: "Evidence metadata invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithName("UpdateEvidenceItem");

api.MapGet("/classified-notes", async (ClassifiedNoteService service, CancellationToken ct) =>
    Results.Ok(await service.ListAsync(ct))).RequirePermission(Permission.ViewEvidence).WithName("ListClassifiedNotes");
api.MapGet("/classified-notes/{id:guid}", async (Guid id, ClassifiedNoteService service, HttpContext httpContext, CancellationToken ct) =>
    await service.FindAsync(id, ct) is { } note ? Results.Ok(note) : ApiProblemDetails.Create(httpContext,
        "Resource not found", "Classified note was not found.", StatusCodes.Status404NotFound, "resource_not_found"))
    .RequirePermission(Permission.ViewEvidence).WithName("GetClassifiedNote");
api.MapPost("/classified-notes", async (SaveClassifiedNoteRequest request, ClassifiedNoteService service, CancellationToken ct) =>
{
    var note = await service.SaveAsync(null, request, ct);
    return Results.Created($"/api/classified-notes/{note!.Id}", note);
}).RequirePermission(Permission.ManageEvidence).WithName("CreateClassifiedNote");
api.MapPut("/classified-notes/{id:guid}", async (Guid id, SaveClassifiedNoteRequest request, ClassifiedNoteService service, HttpContext httpContext, CancellationToken ct) =>
    await service.SaveAsync(id, request, ct) is { } note ? Results.Ok(note) : ApiProblemDetails.Create(httpContext,
        "Resource not found", "Classified note was not found.", StatusCodes.Status404NotFound, "resource_not_found"))
    .RequirePermission(Permission.ManageEvidence).WithName("UpdateClassifiedNote");

foreach (var content in new[] {
    (Route: "evidence-items", Type: "EvidenceItem", Read: Permission.ViewEvidence, Review: Permission.ApproveEvidence),
    (Route: "evidence-file-versions", Type: "EvidenceFileVersion", Read: Permission.ViewEvidence, Review: Permission.ApproveEvidence),
    (Route: "notes", Type: "ClassifiedNote", Read: Permission.ViewEvidence, Review: Permission.ApproveEvidence),
    (Route: "contract-documents", Type: "ContractDocument", Read: Permission.ViewContracts, Review: Permission.ReviewClauses),
    (Route: "extraction-jobs", Type: "ExtractionJob", Read: Permission.ViewContracts, Review: Permission.ReviewClauses),
    (Route: "reports", Type: "Report", Read: Permission.ViewReports, Review: Permission.ManageReports) })
{
    var route = $"/classified-content/{content.Route}";
    api.MapGet(route, async (bool? reviewOnly, int? offset, ClassifiedContentService service, CancellationToken ct) =>
        Results.Ok(await service.ListAsync(content.Type, reviewOnly ?? false, offset ?? 0, ct)))
        .RequirePermission(content.Read).WithName($"ListClassified{content.Type}");
    api.MapGet(route + "/{id:guid}", async (Guid id, ClassifiedContentService service, HttpContext http, CancellationToken ct) =>
        await service.FindAsync(content.Type, id, ct) is { } item ? Results.Ok(item) :
            ApiProblemDetails.Create(http, "Resource not found", "Classified content was not found.", 404, "resource_not_found"))
        .RequirePermission(content.Read).WithName($"GetClassified{content.Type}");
    api.MapGet(route + "/{id:guid}/history", async (Guid id, int? offset, ClassifiedContentService service, HttpContext http, CancellationToken ct) =>
        await service.HistoryAsync(content.Type, id, offset ?? 0, ct) is { } history ? Results.Ok(history) :
            ApiProblemDetails.Create(http, "Resource not found", "Classified content was not found.", 404, "resource_not_found"))
        .RequirePermission(content.Read).WithName($"Get{content.Type}ClassificationHistory");
    api.MapPatch(route + "/{id:guid}/classification", async (Guid id, ReviewClassifiedContentRequest request,
        ClassifiedContentService service, HttpContext http, CancellationToken ct) =>
        await service.ReclassifyAsync(content.Type, id, request, ct) is { } item ? Results.Ok(item) :
            ApiProblemDetails.Create(http, "Resource not found", "Classified content was not found.", 404, "resource_not_found"))
        .RequirePermission(content.Review).WithName($"Review{content.Type}Classification");
}

api.MapGet("/content-classification-review-items", async (
    ContentClassificationReviewService service,
    HttpContext http,
    CancellationToken cancellationToken) =>
    Results.Ok((await service.ListAsync(cancellationToken)).Where(item => item.EntityType != "ContractDocument" ||
        http.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ViewContracts.ToString()))))
.RequirePermission(Permission.ViewEvidence)
.WithName("ListContentClassificationReviewItems");

api.MapPatch("/evidence-items/{evidenceItemId:guid}/classification", async (
    Guid evidenceItemId,
    ReclassifyContentRequest request,
    ContentClassificationReviewService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var evidence = await service.ReclassifyEvidenceAsync(evidenceItemId, request, tenantContext.UserId, cancellationToken);
    return evidence is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Evidence item '{evidenceItemId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(evidence);
})
.RequirePermission(Permission.ApproveEvidence)
.WithName("ReclassifyEvidenceItem");

api.MapGet("/demo/synthetic-dataset", async (
    SyntheticDemoDatasetService service,
    IWebHostEnvironment environment,
    CancellationToken cancellationToken) =>
{
    var packageRoot = DemoContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
    return Results.Ok(await service.GetAsync(packageRoot, cancellationToken));
})
.RequirePermission(Permission.ViewEvidence)
.WithName("GetSyntheticDemoDataset");

api.MapPost("/demo/synthetic-dataset/precheck", async (
    SyntheticDemoDatasetService service,
    IWebHostEnvironment environment,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var packageRoot = DemoContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
    var result = await service.PrecheckAsync(packageRoot, cancellationToken);
    return result.Allowed
        ? Results.Ok(result)
        : ApiProblemDetails.Create(
            httpContext,
            "Synthetic demo dataset precheck failed",
            string.Join(" ", result.Errors),
            StatusCodes.Status400BadRequest,
            "synthetic_demo_dataset_precheck_failed");
})
.RequirePermission(Permission.ManageObligations)
.WithName("PrecheckSyntheticDemoDataset");

api.MapPost("/demo/seed", async (
    SyntheticDemoDatasetService datasetService,
    DemoTenantSeedService seedService,
    IWebHostEnvironment environment,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var packageRoot = DemoContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
        var dataset = await datasetService.GetAsync(packageRoot, cancellationToken);
        var result = await seedService.SeedAsync(dataset, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Ok(result);
    }
    catch (DemoTenantSeedValidationException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Synthetic demo seed rejected",
            exception.Message,
            StatusCodes.Status400BadRequest,
            "synthetic_demo_seed_rejected");
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("SeedDemoTenant");

api.MapDelete("/demo/seed", async (
    SyntheticDemoDatasetService datasetService,
    DemoTenantSeedService seedService,
    IWebHostEnvironment environment,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var packageRoot = DemoContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
        var dataset = await datasetService.GetAsync(packageRoot, cancellationToken);
        var result = await seedService.ResetAsync(dataset, tenantContext.TenantId, tenantContext.UserId, cancellationToken);
        return Results.Ok(result);
    }
    catch (DemoTenantSeedValidationException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Synthetic demo reset rejected",
            exception.Message,
            StatusCodes.Status400BadRequest,
            "synthetic_demo_reset_rejected");
    }
})
.RequirePermission(Permission.ManageObligations)
.WithName("ResetDemoTenantSeed");

api.MapPost("/evidence-requests", async (
    CreateEvidenceRequestRequest request,
    EvidenceRequestService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/evidence-requests/{created.Id}", created);
    }
    catch (EvidenceRequestValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceRequest"] = [exception.Message]
        },
        title: "Evidence request invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithName("CreateEvidenceRequest");

api.MapGet("/evidence-requests", async (
    EvidenceRequestStatus? status,
    DateOnly? dueFrom,
    DateOnly? dueTo,
    Guid? assigneeUserId,
    EvidenceRequestRelatedRecordType? relatedRecordType,
    EvidenceRequestPriority? priority,
    EvidenceRequestService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(
        new EvidenceRequestDashboardQuery(status, dueFrom, dueTo, assigneeUserId, relatedRecordType, priority),
        cancellationToken)))
.RequirePermission(Permission.ViewEvidence)
.WithName("ListEvidenceRequests");

api.MapPost("/evidence-requests/reminders", async (
    EvidenceRequestReminderRequest request,
    EvidenceRequestService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(new { count = await service.SendBulkRemindersAsync(request, tenantContext.UserId, cancellationToken) }))
.RequirePermission(Permission.ManageEvidence)
.WithName("SendEvidenceRequestReminders");

api.MapPut("/evidence-requests/{requestId:guid}/submit", async (
    Guid requestId,
    SubmitEvidenceRequestRequest request,
    EvidenceRequestService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.SubmitAsync(requestId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Evidence request '{requestId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EvidenceRequestValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceRequest"] = [exception.Message]
        },
        title: "Evidence request invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithName("SubmitEvidenceRequest");

api.MapPut("/evidence-requests/{requestId:guid}/review", async (
    Guid requestId,
    ReviewEvidenceRequestRequest request,
    EvidenceRequestService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ReviewAsync(requestId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Evidence request '{requestId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (EvidenceRequestValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceRequest"] = [exception.Message]
        },
        title: "Evidence request invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ApproveEvidence)
.WithName("ReviewEvidenceRequest");

api.MapPost("/evidence-items/{evidenceItemId:guid}/reviews", async (
    Guid evidenceItemId,
    EvidenceReviewRequest request,
    EvidenceApprovalService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var review = await service.ReviewAsync(evidenceItemId, request, tenantContext.UserId, cancellationToken);
        return review is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Evidence item '{evidenceItemId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/evidence-items/{evidenceItemId}/reviews/{review.Id}", review);
    }
    catch (EvidenceReviewValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["evidenceReview"] = [exception.Message]
        },
        title: "Evidence review invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ApproveEvidence)
.WithName("CreateEvidenceReview");

api.MapPost("/evidence-items/{evidenceItemId:guid}/upload-intents", async (
    Guid evidenceItemId,
    EvidenceUploadIntentRequest request,
    EvidenceFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var uploadIntent = await service.CreateEvidenceUploadIntentAsync(
            evidenceItemId,
            request,
            tenantContext.UserId,
            cancellationToken);

        return Results.Created($"/api/evidence-items/{evidenceItemId}/upload-intents/{uploadIntent.Id}", uploadIntent);
    }
    catch (NoCuiAcknowledgementRequiredException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "No-CUI acknowledgement required",
            exception.Message,
            StatusCodes.Status428PreconditionRequired,
            "no_cui_acknowledgement_required");
    }
    catch (EvidenceItemNotFoundException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            exception.Message,
            StatusCodes.Status404NotFound,
            "resource_not_found");
    }
    catch (UploadGuardrailValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Evidence upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["uploadIntent"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithName("CreateEvidenceUploadIntent");

api.MapPost("/evidence-items/{evidenceItemId:guid}/file", async (
    Guid evidenceItemId,
    EvidenceFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (!httpContext.Request.HasFormContentType)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["contentType"] = ["Evidence file upload requires multipart/form-data."]
            },
            title: "Evidence upload rejected",
            detail: "Evidence file upload requires multipart/form-data.",
            statusCode: StatusCodes.Status400BadRequest);
        }

        var form = await httpContext.Request.ReadFormAsync(cancellationToken);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["file"] = ["A file is required."]
            },
            title: "Evidence upload rejected",
            detail: "A file is required.",
            statusCode: StatusCodes.Status400BadRequest);
        }

        if (!Enum.TryParse<ContentClassification>(form["classification"], true, out var classification) ||
            !Enum.IsDefined(classification))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["classification"] = ["An explicit, valid classification is required."]
            });
        }
        var noCuiAttestation = bool.TryParse(form["noCuiAttestation"], out var attestation) && attestation;
        var containsPotentialCui = bool.TryParse(form["containsPotentialCui"], out var potentialCui) && potentialCui;
        await using var stream = file.OpenReadStream();
        var uploaded = await service.UploadEvidenceFileAsync(
            evidenceItemId,
            new EvidenceUploadFileRequest(
                file.FileName,
                file.ContentType,
                file.Length,
                stream,
                noCuiAttestation,
                containsPotentialCui,
                new ContentClassificationRequest(classification, Reason: form["classificationReason"].FirstOrDefault())),
            tenantContext.UserId,
            cancellationToken);

        return Results.Created($"/api/evidence-items/{evidenceItemId}/download", uploaded);
    }
    catch (NoCuiAcknowledgementRequiredException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "No-CUI acknowledgement required",
            exception.Message,
            StatusCodes.Status428PreconditionRequired,
            "no_cui_acknowledgement_required");
    }
    catch (EvidenceItemNotFoundException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            exception.Message,
            StatusCodes.Status404NotFound,
            "resource_not_found");
    }
    catch (UploadGuardrailValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Evidence upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MalwareScanRejectedException exception)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]>
            {
                ["malwareScan"] = [exception.Message]
            },
            title: "Evidence upload rejected",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
    catch (MalwareScanUnavailableException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Malware scanner unavailable",
            exception.Message,
            StatusCodes.Status503ServiceUnavailable,
            "malware_scanner_unavailable");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["upload"] = [exception.Message]
        },
        title: "Evidence upload rejected",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageEvidence)
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("UploadEvidenceFile");

api.MapGet("/cmmc/assessments", async (
    CmmcAssessmentService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ViewCmmc)
.WithName("ListCmmcAssessments");

api.MapGet("/cmmc/controls", async (
    CmmcAssessmentService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListControlLibraryAsync(cancellationToken)))
.RequirePermission(Permission.ViewCmmc)
.WithName("ListCmmcControlLibrary");

api.MapGet("/cmmc/assessments/{assessmentId:guid}", async (
    Guid assessmentId,
    CmmcAssessmentService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var assessment = await service.FindCurrentTenantAsync(assessmentId, cancellationToken);
    return assessment is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(assessment);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("GetCmmcAssessment");

api.MapPost("/cmmc/assessments", async (
    UpsertCmmcAssessmentRequest request,
    CmmcAssessmentService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/cmmc/assessments/{created.Id}", created);
    }
    catch (CmmcAssessmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcAssessment"] = [exception.Message]
        },
        title: "CMMC assessment invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CreateCmmcAssessment");

api.MapPut("/cmmc/assessments/{assessmentId:guid}", async (
    Guid assessmentId,
    UpsertCmmcAssessmentRequest request,
    CmmcAssessmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(assessmentId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (CmmcAssessmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcAssessment"] = [exception.Message]
        },
        title: "CMMC assessment invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("UpdateCmmcAssessment");

api.MapGet("/cmmc/assessments/{assessmentId:guid}/controls", async (
    Guid assessmentId,
    CmmcAssessmentService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var controls = await service.ListControlStatusesAsync(assessmentId, cancellationToken);
    return controls is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(controls);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("ListCmmcControlStatuses");

api.MapGet("/cmmc/assessments/{assessmentId:guid}/responsibility-matrix", async (
    Guid assessmentId,
    CmmcAssessmentService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var matrix = await service.GetResponsibilityMatrixAsync(assessmentId, cancellationToken);
    return matrix is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(matrix);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("GetCmmcResponsibilityMatrix");

api.MapGet("/cmmc/assessments/{assessmentId:guid}/responsibility-matrix/export", async (
    Guid assessmentId,
    CmmcAssessmentService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var csv = await service.ExportResponsibilityMatrixCsvAsync(assessmentId, cancellationToken);
    return csv is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Text(csv, "text/csv");
})
.RequirePermission(Permission.ViewCmmc)
.WithName("ExportCmmcResponsibilityMatrix");

api.MapPatch("/cmmc/assessments/{assessmentId:guid}/controls/{controlId}", async (
    Guid assessmentId,
    string controlId,
    UpsertCmmcControlStatusRequest request,
    CmmcAssessmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpsertControlStatusAsync(
            assessmentId,
            controlId,
            request,
            tenantContext.UserId,
            cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (CmmcAssessmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcControlStatus"] = [exception.Message]
        },
        title: "CMMC control status invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("UpdateCmmcControlStatus");

api.MapGet("/cmmc/assessments/{assessmentId:guid}/gaps", async (
    Guid assessmentId,
    CmmcAssessmentService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var gaps = await service.GetReadinessGapsAsync(assessmentId, cancellationToken);
    return gaps is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(gaps);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("GetCmmcReadinessGaps");

api.MapGet("/cmmc/sprs/rule-sets", async (
    SprsScoringRuleService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(cancellationToken)))
.RequirePermission(Permission.ViewCmmc)
.WithName("ListSprsScoringRuleSets");

api.MapGet("/cmmc/assessments/{assessmentId:guid}/sprs-calculations", async (
    Guid assessmentId,
    SprsScoreCalculationService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var calculations = await service.ListHistoryAsync(assessmentId, cancellationToken);
        return calculations is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(calculations);
    }
    catch (SprsScoreCalculationException exception)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["sprsScoreCalculationHistory"] = [exception.Message] },
            title: "Draft SPRS calculation history unavailable",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ViewCmmc)
.WithName("ListSprsScoreCalculations");

api.MapPost("/cmmc/assessments/{assessmentId:guid}/sprs-calculations", async (
    Guid assessmentId,
    SprsScoreCalculationRequest request,
    SprsScoreCalculationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var calculation = await service.CalculateAsync(
            assessmentId,
            request,
            tenantContext.UserId,
            cancellationToken);
        return calculation is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created(
                $"/api/cmmc/assessments/{assessmentId}/sprs-calculations",
                calculation);
    }
    catch (SprsScoreCalculationException exception)
    {
        return Results.ValidationProblem(
            new Dictionary<string, string[]> { ["sprsScoreCalculation"] = [exception.Message] },
            title: "Draft SPRS score calculation invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CreateSprsScoreCalculation");

api.MapPost("/cmmc/assessments/{assessmentId:guid}/gaps/{controlId}/poam-item", async (
    Guid assessmentId,
    string controlId,
    CreatePoamFromGapRequest request,
    CmmcPoamService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(
            assessmentId,
            new UpsertCmmcPoamItemRequest(
                controlId.Trim(),
                $"Readiness gap for {controlId.Trim()}",
                "Remediate the prioritized CMMC readiness gap and attach supporting evidence.",
                RiskLevel.High,
                PoamStatus.Open,
                request.OwnerUserId,
                request.OwnerFunction,
                request.TargetCompletionAt,
                null,
                null,
                [],
                request.AiOutputId),
            tenantContext.UserId,
            cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' or control '{controlId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/cmmc/assessments/{assessmentId}/poam-items/{created.Id}", created);
    }
    catch (CmmcPoamValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcGapPoamItem"] = [exception.Message]
        },
        title: "CMMC gap POA&M item invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CreateCmmcPoamItemFromGap");

api.MapGet("/cmmc/poam-items", async (
    CmmcPoamService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ViewCmmc)
.WithName("ListCurrentTenantCmmcPoamItems");

api.MapGet("/cmmc/poam-items/{poamItemId:guid}", async (
    Guid poamItemId,
    CmmcPoamService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var item = await service.FindCurrentTenantAsync(poamItemId, cancellationToken);
    return item is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC POA&M item '{poamItemId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(item);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("GetCurrentTenantCmmcPoamItem");

api.MapPatch("/cmmc/poam-items/{poamItemId:guid}", async (
    Guid poamItemId,
    UpsertCmmcPoamItemRequest request,
    CmmcPoamService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateCurrentTenantAsync(poamItemId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC POA&M item '{poamItemId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (CmmcPoamValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcPoamItem"] = [exception.Message]
        },
        title: "CMMC POA&M item invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("UpdateCurrentTenantCmmcPoamItem");

api.MapPost("/cmmc/poam-items/{poamItemId:guid}/close", async (
    Guid poamItemId,
    CmmcPoamService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var closed = await service.CloseCurrentTenantAsync(
        poamItemId,
        tenantContext.UserId,
        DateOnly.FromDateTime(DateTime.UtcNow),
        cancellationToken);
    return closed is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC POA&M item '{poamItemId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(closed);
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CloseCurrentTenantCmmcPoamItem");

api.MapGet("/cmmc/assessments/{assessmentId:guid}/poam-items", async (
    Guid assessmentId,
    CmmcPoamService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var items = await service.ListCurrentTenantAsync(assessmentId, cancellationToken);
    return items is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"CMMC assessment '{assessmentId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(items);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("ListCmmcPoamItems");

api.MapPost("/cmmc/assessments/{assessmentId:guid}/poam-items", async (
    Guid assessmentId,
    UpsertCmmcPoamItemRequest request,
    CmmcPoamService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(assessmentId, request, tenantContext.UserId, cancellationToken);
        return created is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC assessment '{assessmentId}' or control '{request.ControlId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Created($"/api/cmmc/assessments/{assessmentId}/poam-items/{created.Id}", created);
    }
    catch (CmmcPoamValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcPoamItem"] = [exception.Message]
        },
        title: "CMMC POA&M item invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CreateCmmcPoamItem");

api.MapPatch("/cmmc/assessments/{assessmentId:guid}/poam-items/{poamItemId:guid}", async (
    Guid assessmentId,
    Guid poamItemId,
    UpsertCmmcPoamItemRequest request,
    CmmcPoamService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(assessmentId, poamItemId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC POA&M item '{poamItemId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (CmmcPoamValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcPoamItem"] = [exception.Message]
        },
        title: "CMMC POA&M item invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("UpdateCmmcPoamItem");

api.MapGet("/cmmc/affirmations", async (
    CmmcAffirmationService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ViewCmmc)
.WithName("ListCmmcAffirmations");

api.MapPost("/cmmc/affirmations", async (
    UpsertCmmcAffirmationRequest request,
    CmmcAffirmationService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/cmmc/affirmations/{created.Id}", created);
    }
    catch (CmmcAffirmationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcAffirmation"] = [exception.Message]
        },
        title: "CMMC affirmation invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CreateCmmcAffirmation");

api.MapPatch("/cmmc/affirmations/{affirmationId:guid}", async (
    Guid affirmationId,
    UpsertCmmcAffirmationRequest request,
    CmmcAffirmationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.UpdateAsync(affirmationId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"CMMC affirmation '{affirmationId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(updated);
    }
    catch (CmmcAffirmationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cmmcAffirmation"] = [exception.Message]
        },
        title: "CMMC affirmation invalid",
        detail: exception.Message,
        statusCode: StatusCodes.Status400BadRequest);
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("UpdateCmmcAffirmation");

api.MapGet("/evidence-items/{evidenceItemId:guid}/download", async (
    Guid evidenceItemId,
    EvidenceFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var file = await service.GetLatestFileForDownloadAsync(evidenceItemId, tenantContext.UserId, cancellationToken);
    return file is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Evidence file for item '{evidenceItemId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(file);
})
.RequirePermission(Permission.ViewEvidence)
.WithName("DownloadEvidenceFileMetadata");

api.MapGet("/evidence-items/{evidenceItemId:guid}/file/content", async (
    Guid evidenceItemId,
    EvidenceFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var file = await service.OpenLatestFileForDownloadAsync(evidenceItemId, tenantContext.UserId, cancellationToken);
        return file is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Evidence file content for item '{evidenceItemId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.File(
                file.StoredFile.Content,
                file.Version.ContentType,
                file.Version.FileName,
                lastModified: file.StoredFile.LastModified,
                entityTag: null,
                enableRangeProcessing: false);
    }
    catch (EvidenceFileDownloadUnavailableException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Evidence file unavailable",
            exception.Message,
            StatusCodes.Status409Conflict,
            "evidence_file_unavailable");
    }
})
.RequirePermission(Permission.ViewEvidence)
.WithName("DownloadEvidenceFileContent");

api.MapDelete("/evidence-items/{evidenceItemId:guid}/file", async (
    Guid evidenceItemId,
    EvidenceFileService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var deleted = await service.DeleteLatestFileAsync(evidenceItemId, tenantContext.UserId, cancellationToken);
    return deleted is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            $"Evidence file for item '{evidenceItemId}' was not found.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(deleted);
})
.RequirePermission(Permission.ManageEvidence)
.WithName("DeleteEvidenceFileMetadata");

api.MapGet("/tenant-members", async (
    TenantMembershipService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantMembersAsync(cancellationToken)))
.RequirePermission(Permission.ManageUsers)
.WithName("ListCurrentTenantMembers");

api.MapPost("/tenant-members", async (
    AssignTenantMemberRequest request,
    TenantMembershipService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var member = await service.AssignAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/tenant-members/{member.MembershipId}", member);
    }
    catch (DuplicateMembershipException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Duplicate tenant membership",
            exception.Message,
            StatusCodes.Status409Conflict,
            "duplicate_membership");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["membership"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("AssignTenantMember");

api.MapPatch("/tenant-members/{membershipId:guid}/status", async (
    Guid membershipId,
    UpdateTenantMembershipStatusRequest request,
    TenantMembershipService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var member = await service.UpdateStatusAsync(membershipId, request, tenantContext.UserId, cancellationToken);
        return member is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Tenant membership was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(member);
    }
    catch (TenantMembershipStatusChangeDeniedException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Membership status change denied",
            exception.Message,
            StatusCodes.Status409Conflict,
            "membership_status_change_denied");
    }
    catch (TenantMembershipStatusChangeConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Membership status change conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "membership_status_change_conflict");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["reason"] = [exception.Message]
        });
    }
})
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.RequirePermission(Permission.ManageUsers)
.WithName("UpdateTenantMembershipStatus");

api.MapGet("/tenant-invitations", async (
    TenantInvitationService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantInvitationsAsync(cancellationToken)))
.RequirePermission(Permission.ManageUsers)
.WithName("ListCurrentTenantInvitations");

api.MapPost("/tenant-invitations", async (
    CreateTenantInvitationRequest request,
    TenantInvitationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var invitation = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/tenant-invitations/{invitation.InvitationId}", invitation);
    }
    catch (DuplicateInvitationException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Duplicate tenant invitation",
            exception.Message,
            StatusCodes.Status409Conflict,
            "duplicate_invitation");
    }
    catch (ExistingTenantUserException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Tenant user already exists",
            exception.Message,
            StatusCodes.Status409Conflict,
            "tenant_user_exists");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["invitation"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("CreateTenantInvitation");

api.MapPost("/invitations/{token}/accept", async (
    string token,
    AcceptTenantInvitationRequest request,
    TenantInvitationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var invitation = await service.AcceptAsync(
            token,
            request,
            tenantContext.UserId,
            tenantContext.UserEmail,
            cancellationToken);

        return invitation is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "This invitation link is invalid or was replaced by a newer email. Use the newest invitation email or ask an administrator to resend it.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(invitation);
    }
    catch (InvalidInvitationStateException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["invitation"] = [exception.Message]
        });
    }
    catch (ExistingTenantUserException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Tenant user already exists",
            exception.Message,
            StatusCodes.Status409Conflict,
            "tenant_user_exists");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["invitation"] = [exception.Message]
        });
    }
})
.AllowWithoutTenantMembership()
.WithMetadata(new SuppressAtomicMutationTransactionMetadata())
.WithName("AcceptTenantInvitation");

api.MapGet("/invitations/{token}", async (
    string token,
    TenantInvitationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var invitation = await service.GetAcceptanceContextAsync(token, tenantContext.UserEmail, cancellationToken);
        return invitation is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "This invitation link is invalid or was replaced by a newer email. Use the newest invitation email or ask an administrator to resend it.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(invitation);
    }
    catch (InvalidInvitationStateException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["invitation"] = [exception.Message] });
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["invitation"] = [exception.Message] });
    }
})
.AllowWithoutTenantMembership()
.WithName("GetInvitationAcceptanceContext");

api.MapPost("/tenant-invitations/{invitationId:guid}/resend", async (
    Guid invitationId,
    TenantInvitationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var invitation = await service.ResendCurrentTenantAsync(invitationId, tenantContext.UserId, cancellationToken);
        return invitation is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Invitation was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(invitation);
    }
    catch (InvalidInvitationStateException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["invitation"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("ResendTenantInvitation");

api.MapPost("/tenant-invitations/{invitationId:guid}/expire", async (
    Guid invitationId,
    TenantInvitationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var invitation = await service.ExpireAsync(invitationId, tenantContext.UserId, cancellationToken);
    return invitation is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "Invitation was not found in the current tenant scope.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(invitation);
})
.RequirePermission(Permission.ManageUsers)
.WithName("ExpireTenantInvitation");

api.MapPost("/tenant-invitations/{invitationId:guid}/revoke", async (
    Guid invitationId,
    RevokeTenantInvitationRequest request,
    TenantInvitationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var invitation = await service.RevokeAsync(invitationId, request, tenantContext.UserId, cancellationToken);
        return invitation is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Invitation was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(invitation);
    }
    catch (InvalidInvitationStateException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["invitation"] = [exception.Message] });
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("RevokeTenantInvitation");

api.MapGet("/enterprise/saml-configurations", async (
    SamlIdentityProviderConfigurationService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListCurrentTenantAsync(cancellationToken)))
.RequirePermission(Permission.ManageUsers)
.WithName("ListSamlIdentityProviderConfigurations");

api.MapPost("/enterprise/saml-configurations", async (
    UpsertSamlIdentityProviderConfigurationRequest request,
    SamlIdentityProviderConfigurationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var configuration = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/saml-configurations/{configuration.Id}", configuration);
    }
    catch (SamlConfigurationValidationException exception) when (
        exception.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Duplicate SAML configuration",
            exception.Message,
            StatusCodes.Status409Conflict,
            "duplicate_saml_configuration");
    }
    catch (SamlConfigurationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["samlConfiguration"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("CreateSamlIdentityProviderConfiguration");

api.MapPost("/enterprise/saml-configurations/{configurationId:guid}/test", async (
    Guid configurationId,
    SamlIdentityProviderConfigurationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var configuration = await service.TestAsync(configurationId, tenantContext.UserId, cancellationToken);
    return configuration is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "SAML configuration was not found in the current tenant scope.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(configuration);
})
.RequirePermission(Permission.ManageUsers)
.WithName("TestSamlIdentityProviderConfiguration");

api.MapPost("/enterprise/saml-configurations/{configurationId:guid}/enable", async (
    Guid configurationId,
    SamlIdentityProviderConfigurationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var configuration = await service.EnableAsync(configurationId, tenantContext.UserId, cancellationToken);
        return configuration is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "SAML configuration was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(configuration);
    }
    catch (SamlConfigurationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["samlConfiguration"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("EnableSamlIdentityProviderConfiguration");

api.MapPost("/enterprise/saml-configurations/{configurationId:guid}/disable", async (
    Guid configurationId,
    SamlIdentityProviderConfigurationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var configuration = await service.DisableAsync(configurationId, tenantContext.UserId, cancellationToken);
    return configuration is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "SAML configuration was not found in the current tenant scope.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(configuration);
})
.RequirePermission(Permission.ManageUsers)
.WithName("DisableSamlIdentityProviderConfiguration");

api.MapPost("/enterprise/saml-configurations/{configurationId:guid}/archive", async (
    Guid configurationId,
    SamlIdentityProviderConfigurationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var configuration = await service.ArchiveAsync(configurationId, tenantContext.UserId, cancellationToken);
    return configuration is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "SAML configuration was not found in the current tenant scope.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(configuration);
})
.RequirePermission(Permission.ManageUsers)
.WithName("ArchiveSamlIdentityProviderConfiguration");

api.MapPost("/enterprise/saml-configurations/{configurationId:guid}/rotate-certificate", async (
    Guid configurationId,
    RotateSamlCertificateRequest request,
    SamlIdentityProviderConfigurationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var configuration = await service.RotateCertificateAsync(configurationId, request, tenantContext.UserId, cancellationToken);
        return configuration is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "SAML configuration was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(configuration);
    }
    catch (SamlConfigurationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["samlConfiguration"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("RotateSamlIdentityProviderCertificate");

api.MapGet("/enterprise/sso-policy", async (
    SsoSignInEnforcementService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.GetPolicyAsync(cancellationToken)))
.RequirePermission(Permission.ManageUsers)
.WithName("GetTenantSsoPolicy");

api.MapPut("/enterprise/sso-policy", async (
    UpdateTenantSsoPolicyRequest request,
    SsoSignInEnforcementService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.UpdatePolicyAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (SsoSignInValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["ssoPolicy"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("UpdateTenantSsoPolicy");

api.MapPost("/enterprise/sso/account-links", async (
    CreateSamlAccountLinkRequest request,
    SsoSignInEnforcementService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var link = await service.LinkAccountAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/sso/account-links/{link.Id}", link);
    }
    catch (SsoSignInValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["ssoAccountLink"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("CreateSamlAccountLink");

api.MapPost("/enterprise/sso/sign-in-evaluations", async (
    SsoSignInEvaluationRequest request,
    SsoSignInEnforcementService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.EvaluateSamlSignInAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (SsoSignInValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["ssoSignIn"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("EvaluateSsoSignIn");

api.MapPost("/enterprise/sso/break-glass", async (
    CreateBreakGlassAccessRequest request,
    SsoSignInEnforcementService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var grant = await service.CreateBreakGlassGrantAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/sso/break-glass/{grant.Id}", grant);
    }
    catch (SsoSignInValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["breakGlass"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("CreateBreakGlassAccessGrant");

api.MapPost("/enterprise/sso/break-glass/{grantId:guid}/use", async (
    Guid grantId,
    SsoSignInEnforcementService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var result = await service.UseBreakGlassGrantAsync(grantId, tenantContext.UserId, cancellationToken);
    return result is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "Break-glass access grant was not found in the current tenant scope.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(result);
})
.RequirePermission(Permission.ManageUsers)
.WithName("UseBreakGlassAccessGrant");

api.MapGet("/enterprise/scim/configuration", async (
    ScimProvisioningService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.GetConfigurationAsync(cancellationToken)))
.RequirePermission(Permission.ManageUsers)
.WithName("GetScimProvisioningConfiguration");

api.MapPost("/enterprise/scim/enable", async (
    EnableScimProvisioningRequest request,
    ScimProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.EnableAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (ScimProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["scim"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("EnableScimProvisioning");

api.MapPost("/enterprise/scim/token/rotate", async (
    ScimProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var result = await service.RotateTokenAsync(tenantContext.UserId, cancellationToken);
    return result is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SCIM provisioning is not enabled for the current tenant.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(result);
})
.RequirePermission(Permission.ManageUsers)
.WithName("RotateScimToken");

api.MapPost("/enterprise/scim/token/revoke", async (
    ScimProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var configuration = await service.RevokeTokenAsync(tenantContext.UserId, cancellationToken);
    return configuration is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SCIM provisioning is not enabled for the current tenant.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(configuration);
})
.RequirePermission(Permission.ManageUsers)
.WithName("RevokeScimToken");

api.MapPut("/enterprise/scim/group-mappings", async (
    UpsertScimGroupMappingRequest request,
    ScimProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.UpsertGroupMappingAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (ScimProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["scimGroupMapping"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("UpsertScimGroupMapping");

api.MapPut("/enterprise/scim/users", async (
    ScimProvisionUserRequest request,
    ScimProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ProvisionUserAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (ScimProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["scimUser"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("ProvisionScimUser");

api.MapPost("/enterprise/scim/users/{externalId}/reactivate", async (
    string externalId,
    ScimTokenRequest request,
    ScimProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.ReactivateUserAsync(request, externalId, tenantContext.UserId, cancellationToken));
    }
    catch (ScimProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["scimUser"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("ReactivateScimUser");

api.MapPost("/enterprise/scim/users/{externalId}/groups", async (
    string externalId,
    ScimGroupAssignmentRequest request,
    ScimProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.AssignGroupAsync(request, externalId, tenantContext.UserId, cancellationToken));
    }
    catch (ScimProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["scimGroup"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("AssignScimUserGroup");

api.MapDelete("/enterprise/scim/users/{externalId}/groups", async (
    string externalId,
    [FromBody] ScimGroupAssignmentRequest request,
    ScimProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.RemoveGroupAsync(request, externalId, tenantContext.UserId, cancellationToken));
    }
    catch (ScimProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["scimGroup"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageUsers)
.WithName("RemoveScimUserGroup");

api.MapGet("/enterprise/government-cloud-environments", async (
    GovernmentCloudEnvironmentService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("ListGovernmentCloudEnvironments");

api.MapPost("/enterprise/government-cloud-environments", async (
    UpsertGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var environment = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/government-cloud-environments/{environment.Id}", environment);
    }
    catch (GovernmentCloudEnvironmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["environment"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateGovernmentCloudEnvironment");

api.MapPut("/enterprise/government-cloud-environments/{environmentId:guid}", async (
    Guid environmentId,
    UpsertGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var environment = await service.UpdateAsync(environmentId, request, tenantContext.UserId, cancellationToken);
        return environment is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(environment);
    }
    catch (GovernmentCloudEnvironmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["environment"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("UpdateGovernmentCloudEnvironment");

api.MapPost("/enterprise/government-cloud-environments/{environmentId:guid}/submit-review", async (
    Guid environmentId,
    ReviewGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var environment = await service.SubmitForReviewAsync(environmentId, request, tenantContext.UserId, cancellationToken);
        return environment is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(environment);
    }
    catch (GovernmentCloudEnvironmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["environmentReview"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("SubmitGovernmentCloudEnvironmentReview");

api.MapPost("/enterprise/government-cloud-environments/{environmentId:guid}/approve", async (
    Guid environmentId,
    ReviewGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var environment = await service.ApproveAsync(environmentId, request, tenantContext.UserId, cancellationToken);
        return environment is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(environment);
    }
    catch (GovernmentCloudEnvironmentValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["environmentApproval"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ApproveGovernmentCloudEnvironment");

api.MapPost("/enterprise/government-cloud-environments/{environmentId:guid}/block", async (
    Guid environmentId,
    ReviewGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var environment = await service.BlockAsync(environmentId, request, tenantContext.UserId, cancellationToken);
    return environment is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(environment);
})
.RequirePermission(Permission.ManageTenant)
.WithName("BlockGovernmentCloudEnvironment");

api.MapPost("/enterprise/government-cloud-environments/{environmentId:guid}/deploy", async (
    Guid environmentId,
    ReviewGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var environment = await service.MarkDeployedAsync(environmentId, request, tenantContext.UserId, cancellationToken);
    return environment is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(environment);
})
.RequirePermission(Permission.ManageTenant)
.WithName("DeployGovernmentCloudEnvironment");

api.MapPost("/enterprise/government-cloud-environments/{environmentId:guid}/retire", async (
    Guid environmentId,
    ReviewGovernmentCloudEnvironmentRequest request,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var environment = await service.RetireAsync(environmentId, request, tenantContext.UserId, cancellationToken);
    return environment is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(environment);
})
.RequirePermission(Permission.ManageTenant)
.WithName("RetireGovernmentCloudEnvironment");

api.MapPost("/enterprise/government-cloud-environments/{environmentId:guid}/select-regulated-deployment", async (
    Guid environmentId,
    GovernmentCloudEnvironmentService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var result = await service.SelectForRegulatedTenantDeploymentAsync(environmentId, tenantContext.UserId, cancellationToken);
    return result is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud environment was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(result);
})
.RequirePermission(Permission.ManageTenant)
.WithName("SelectGovernmentCloudEnvironmentForRegulatedDeployment");

api.MapGet("/enterprise/regulated-tenant-provisioning", async (
    RegulatedTenantProvisioningService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("ListRegulatedTenantProvisioningRequests");

api.MapPost("/enterprise/regulated-tenant-provisioning", async (
    CreateRegulatedTenantProvisioningRequest request,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/regulated-tenant-provisioning/{created.Id}", created);
    }
    catch (RegulatedTenantProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["regulatedTenantProvisioning"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateRegulatedTenantProvisioningRequest");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/approvals", async (
    Guid requestId,
    RegulatedProvisioningApprovalRequest request,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ApproveAsync(requestId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (RegulatedTenantProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["regulatedTenantProvisioningApproval"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ApproveRegulatedTenantProvisioningRequest");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/checklist", async (
    Guid requestId,
    RegulatedProvisioningChecklistRequest request,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.CompleteChecklistItemAsync(requestId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("CompleteRegulatedTenantProvisioningChecklistItem");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/start", async (
    Guid requestId,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.StartProvisioningAsync(requestId, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (RegulatedTenantProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["regulatedTenantProvisioningStart"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("StartRegulatedTenantProvisioning");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/validation", async (
    Guid requestId,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.MarkValidationAsync(requestId, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("ValidateRegulatedTenantProvisioning");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/complete", async (
    Guid requestId,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.CompleteProvisioningAsync(requestId, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (RegulatedTenantProvisioningValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["regulatedTenantProvisioningComplete"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CompleteRegulatedTenantProvisioning");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/fail", async (
    Guid requestId,
    RegulatedProvisioningFailureRequest request,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.RecordFailureAsync(requestId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("FailRegulatedTenantProvisioning");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/suspend", async (
    Guid requestId,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.SuspendAsync(requestId, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("SuspendRegulatedTenantProvisioning");

api.MapPost("/enterprise/regulated-tenant-provisioning/{requestId:guid}/retire", async (
    Guid requestId,
    RegulatedTenantProvisioningService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.RetireAsync(requestId, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Regulated tenant provisioning request was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("RetireRegulatedTenantProvisioning");

api.MapPost("/enterprise/government-cloud-release-readiness", async (
    CreateGovernmentCloudReleaseReadinessRequest request,
    GovernmentCloudReleaseReadinessService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/government-cloud-release-readiness/{created.Id}", created);
    }
    catch (GovernmentCloudReleaseReadinessValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["releaseReadiness"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateGovernmentCloudReleaseReadiness");

api.MapPost("/enterprise/government-cloud-release-readiness/{readinessId:guid}/checklist", async (
    Guid readinessId,
    CompleteGovernmentCloudReleaseChecklistRequest request,
    GovernmentCloudReleaseReadinessService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.CompleteChecklistAsync(readinessId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud release readiness record was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("CompleteGovernmentCloudReleaseChecklist");

api.MapPost("/enterprise/government-cloud-release-readiness/{readinessId:guid}/evidence", async (
    Guid readinessId,
    GovernmentCloudReleaseEvidenceRequest request,
    GovernmentCloudReleaseReadinessService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.LinkEvidenceAsync(readinessId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud release readiness record was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("LinkGovernmentCloudReleaseEvidence");

api.MapPost("/enterprise/government-cloud-release-readiness/{readinessId:guid}/gaps", async (
    Guid readinessId,
    GovernmentCloudReleaseGapRequest request,
    GovernmentCloudReleaseReadinessService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.AddGapAsync(readinessId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud release readiness record was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("AddGovernmentCloudReleaseGap");

api.MapPost("/enterprise/government-cloud-release-readiness/{readinessId:guid}/approve", async (
    Guid readinessId,
    GovernmentCloudReleaseApprovalRequest request,
    GovernmentCloudReleaseReadinessService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ApproveAsync(readinessId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud release readiness record was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (GovernmentCloudReleaseReadinessValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["releaseApproval"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ApproveGovernmentCloudRelease");

api.MapPost("/enterprise/government-cloud-release-readiness/{readinessId:guid}/deploy", async (
    Guid readinessId,
    GovernmentCloudReleaseDeploymentRequest request,
    GovernmentCloudReleaseReadinessService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.DeployAsync(readinessId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Government cloud release readiness record was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (GovernmentCloudReleaseReadinessValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["releaseDeployment"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("DeployGovernmentCloudRelease");

api.MapGet("/enterprise/fedramp/control-mappings", async (
    string? family,
    FedRampGapSeverity? severity,
    string? owner,
    DateOnly? targetDate,
    FedRampControlMappingService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(new FedRampGapReportFilter(family, severity, owner, targetDate), cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("ListFedRampControlMappings");

api.MapPost("/enterprise/fedramp/control-mappings", async (
    CreateFedRampControlMappingRequest request,
    FedRampControlMappingService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/fedramp/control-mappings/{created.Id}", created);
    }
    catch (FedRampControlMappingValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["fedRampControlMapping"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateFedRampControlMapping");

api.MapPost("/enterprise/fedramp/control-mappings/{mappingId:guid}/evidence", async (
    Guid mappingId,
    FedRampEvidenceLinkRequest request,
    FedRampControlMappingService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.LinkEvidenceAsync(mappingId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "FedRAMP control mapping was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("LinkFedRampControlEvidence");

api.MapPost("/enterprise/fedramp/control-mappings/{mappingId:guid}/gaps", async (
    Guid mappingId,
    FedRampGapRequest request,
    FedRampControlMappingService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var updated = await service.AddGapAsync(mappingId, request, tenantContext.UserId, cancellationToken);
    return updated is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "FedRAMP control mapping was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(updated);
})
.RequirePermission(Permission.ManageTenant)
.WithName("AddFedRampControlGap");

api.MapPost("/enterprise/fedramp/control-mappings/{mappingId:guid}/state", async (
    Guid mappingId,
    FedRampControlReviewRequest request,
    FedRampControlMappingService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ChangeStateAsync(mappingId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "FedRAMP control mapping was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (FedRampControlMappingValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["fedRampControlReview"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ChangeFedRampControlMappingState");

api.MapPost("/enterprise/trust-artifacts", async (
    CreateTrustArtifactRequest request,
    TrustArtifactLibraryService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var created = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/trust-artifacts/{created.Id}", created);
    }
    catch (TrustArtifactValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["trustArtifact"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateTrustArtifact");

api.MapPost("/enterprise/trust-artifacts/{artifactId:guid}/status", async (
    Guid artifactId,
    TrustArtifactStatusRequest request,
    TrustArtifactLibraryService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var updated = await service.ChangeStatusAsync(artifactId, request, tenantContext.UserId, cancellationToken);
        return updated is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Trust artifact was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(updated);
    }
    catch (TrustArtifactValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["trustArtifactStatus"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ChangeTrustArtifactStatus");

api.MapPost("/enterprise/trust-artifacts/{artifactId:guid}/share", async (
    Guid artifactId,
    TrustArtifactShareRequest request,
    TrustArtifactLibraryService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var result = await service.ShareAsync(artifactId, request, tenantContext.UserId, cancellationToken);
    return result is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Trust artifact was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(result);
})
.RequirePermission(Permission.ManageTenant)
.WithName("ShareTrustArtifact");

api.MapPost("/enterprise/fedramp/readiness-packages", async (
    CreateFedRampReadinessPackageRequest request,
    FedRampReadinessExportPackageService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.GenerateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/fedramp/readiness-packages/{package.Id}", package);
    }
    catch (FedRampReadinessPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["fedRampReadinessPackage"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("GenerateFedRampReadinessPackage");

api.MapPost("/enterprise/fedramp/readiness-packages/{packageId:guid}/status", async (
    Guid packageId,
    FedRampReadinessPackageStatusRequest request,
    FedRampReadinessExportPackageService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var package = await service.ChangeStatusAsync(packageId, request, tenantContext.UserId, cancellationToken);
    return package is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "FedRAMP readiness package was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(package);
})
.RequirePermission(Permission.ManageTenant)
.WithName("ChangeFedRampReadinessPackageStatus");

api.MapPost("/enterprise/fedramp/readiness-packages/{packageId:guid}/share", async (
    Guid packageId,
    FedRampReadinessPackageShareRequest request,
    FedRampReadinessExportPackageService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.ShareAsync(packageId, request, tenantContext.UserId, cancellationToken);
        return package is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "FedRAMP readiness package was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(package);
    }
    catch (FedRampReadinessPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["fedRampReadinessPackageShare"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ShareFedRampReadinessPackage");

api.MapGet("/compliance/ssp/sections", async (
    SspSectionService service,
    CancellationToken cancellationToken) =>
{
    var sections = await service.ListAsync(cancellationToken);
    return Results.Ok(sections);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("ListSspSections");

api.MapGet("/compliance/ssp/sections/{sectionId:guid}", async (
    Guid sectionId,
    SspSectionService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var section = await service.GetAsync(sectionId, cancellationToken);
    return section is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP section was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(section);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("GetSspSection");

api.MapPost("/compliance/ssp/sections", async (
    CreateSspSectionRequest request,
    SspSectionService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var section = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/compliance/ssp/sections/{section.Id}", section);
    }
    catch (SspSectionValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspSection"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("CreateSspSection");

api.MapPut("/compliance/ssp/sections/{sectionId:guid}", async (
    Guid sectionId,
    UpdateSspSectionRequest request,
    SspSectionService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var section = await service.UpdateAsync(sectionId, request, tenantContext.UserId, cancellationToken);
        return section is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP section was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(section);
    }
    catch (SspSectionValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspSection"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("UpdateSspSection");

api.MapPost("/compliance/ssp/sections/{sectionId:guid}/status", async (
    Guid sectionId,
    SspSectionStatusRequest request,
    SspSectionService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var section = await service.ChangeStatusAsync(sectionId, request, tenantContext.UserId, cancellationToken);
        return section is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP section was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(section);
    }
    catch (SspSectionValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspSectionStatus"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("ChangeSspSectionStatus");

api.MapGet("/compliance/ssp/sections/{sectionId:guid}/narratives", async (
    Guid sectionId,
    SspNarrativeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var narratives = await service.ListAsync(sectionId, cancellationToken);
    return narratives is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP section was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(narratives);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("ListSspNarratives");

api.MapGet("/compliance/ssp/sections/{sectionId:guid}/narratives/{narrativeId:guid}", async (
    Guid sectionId,
    Guid narrativeId,
    SspNarrativeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var narrative = await service.GetAsync(sectionId, narrativeId, cancellationToken);
    return narrative is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP narrative was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(narrative);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("GetSspNarrative");

api.MapPost("/compliance/ssp/sections/{sectionId:guid}/narratives", async (
    Guid sectionId,
    GenerateSspNarrativeDraftRequest request,
    SspNarrativeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var narrative = await service.GenerateAsync(sectionId, request, cancellationToken);
        return narrative is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP section was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Created($"/api/compliance/ssp/sections/{sectionId}/narratives/{narrative.Id}", narrative);
    }
    catch (SspNarrativeValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspNarrative"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("GenerateSspNarrativeDraft");

api.MapPut("/compliance/ssp/sections/{sectionId:guid}/narratives/{narrativeId:guid}", async (
    Guid sectionId,
    Guid narrativeId,
    EditSspNarrativeDraftRequest request,
    SspNarrativeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var narrative = await service.EditAsync(sectionId, narrativeId, request, cancellationToken);
        return narrative is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP narrative was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(narrative);
    }
    catch (SspNarrativeValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspNarrative"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("EditSspNarrativeDraft");

api.MapPost("/compliance/ssp/sections/{sectionId:guid}/narratives/{narrativeId:guid}/approve", async (
    Guid sectionId,
    Guid narrativeId,
    ApproveSspNarrativeRequest request,
    SspNarrativeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var narrative = await service.ApproveAsync(sectionId, narrativeId, request, cancellationToken);
        return narrative is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP narrative was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(narrative);
    }
    catch (SspNarrativeValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspNarrativeApproval"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageCmmc)
.WithName("ApproveSspNarrative");

api.MapGet("/compliance/ssp/sections/{sectionId:guid}/narratives/{narrativeId:guid}/comparison", async (
    Guid sectionId,
    Guid narrativeId,
    SspNarrativeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var comparison = await service.CompareAsync(sectionId, narrativeId, cancellationToken);
    return comparison is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP narrative was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(comparison);
})
.RequirePermission(Permission.ViewCmmc)
.WithName("CompareSspNarrative");

api.MapGet("/compliance/ssp/export-packages", async (
    SspExportPackageService service,
    CancellationToken cancellationToken) =>
{
    var packages = await service.ListAsync(cancellationToken);
    return Results.Ok(packages);
})
.RequirePermission(Permission.ExportReports)
.WithName("ListSspExportPackages");

api.MapGet("/compliance/ssp/export-policy", async (
    SspExportPackageService service,
    CancellationToken cancellationToken) => Results.Ok(await service.GetPolicyAsync(cancellationToken)))
.RequireAnyPermission(Permission.ExportReports, Permission.ManageTenant)
.WithName("GetSspExportPolicy");

api.MapPut("/compliance/ssp/export-policy", async (
    UpdateSspExportPolicyRequest request,
    SspExportPackageService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.UpdatePolicyAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (SspExportPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspExportPolicy"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("UpdateSspExportPolicy");

api.MapGet("/compliance/ssp/export-packages/{packageId:guid}", async (
    Guid packageId,
    SspExportPackageService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var package = await service.GetAsync(packageId, cancellationToken);
    return package is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP export package was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(package);
})
.RequirePermission(Permission.ExportReports)
.WithName("GetSspExportPackage");

api.MapPost("/compliance/ssp/export-packages", async (
    CreateSspExportPackageRequest request,
    SspExportPackageService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.GenerateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/compliance/ssp/export-packages/{package.Id}", package);
    }
    catch (SspExportPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspExportPackage"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ExportReports)
.WithName("GenerateSspExportPackage");

api.MapPost("/compliance/ssp/export-packages/{packageId:guid}/external-share-approval", async (
    Guid packageId,
    SspExternalShareApprovalRequest request,
    SspExportPackageService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.ApproveExternalShareAsync(packageId, request, tenantContext.UserId, cancellationToken);
        return package is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP export package was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(package);
    }
    catch (SspExportPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspExportPackage"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ApproveSspExportPackageExternalShare");

api.MapPost("/compliance/ssp/export-packages/{packageId:guid}/external-share-record", async (
    Guid packageId,
    SspExternalShareRequest request,
    SspExportPackageService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.RecordExternalShareAsync(packageId, request, tenantContext.UserId, cancellationToken);
        return package is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP export package was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(package);
    }
    catch (SspExportPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspExportPackage"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ExportReports)
.WithName("RecordSspExportPackageExternalShare");

api.MapPost("/compliance/ssp/export-packages/{packageId:guid}/share", async (
    Guid packageId,
    SspExternalShareRequest request,
    SspExportPackageService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var package = await service.RecordExternalShareAsync(packageId, request, tenantContext.UserId, cancellationToken);
        return package is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "SSP export package was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(package);
    }
    catch (SspExportPackageValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["sspExportPackage"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ExportReports)
.WithName("ShareSspExportPackage");

api.MapPost("/enterprise/cui/enclaves", async (
    CreateCuiEnclaveBoundaryRequest request,
    CuiEnclaveBoundaryService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var enclave = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/enterprise/cui/enclaves/{enclave.Id}", enclave);
    }
    catch (CuiEnclaveBoundaryValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["cuiEnclave"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateCuiEnclaveBoundary");

api.MapPost("/enterprise/cui/enclaves/{enclaveId:guid}/status", async (
    Guid enclaveId,
    CuiEnclaveStatusRequest request,
    CuiEnclaveBoundaryService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var enclave = await service.ChangeStatusAsync(enclaveId, request, tenantContext.UserId, cancellationToken);
        return enclave is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI enclave boundary was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(enclave);
    }
    catch (CuiEnclaveBoundaryValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["cuiEnclaveStatus"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ChangeCuiEnclaveBoundaryStatus");

api.MapPost("/enterprise/cui/enclaves/{enclaveId:guid}/processing-check", async (
    Guid enclaveId,
    CuiProcessingRequest request,
    CuiEnclaveBoundaryService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var decision = await service.EvaluateProcessingAsync(enclaveId, request, tenantContext.UserId, cancellationToken);
    return decision is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI enclave boundary was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(decision);
})
.RequirePermission(Permission.ManageTenant)
.WithName("EvaluateCuiEnclaveProcessing");

api.MapPost("/enterprise/cui/customer-managed-key-policies", async (
    RegisterCustomerManagedKeyPolicyRequest request,
    CustomerManagedKeyPolicyService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    var policy = await service.RegisterAsync(request, tenantContext.UserId, cancellationToken);
    return Results.Created($"/api/enterprise/cui/customer-managed-key-policies/{policy.Id}", policy);
})
.RequirePermission(Permission.ManageTenant)
.WithName("RegisterCustomerManagedKeyPolicy");

api.MapPost("/enterprise/cui/customer-managed-key-policies/{policyId:guid}/validate", async (
    Guid policyId,
    CustomerManagedKeyValidationRequest request,
    CustomerManagedKeyPolicyService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var policy = await service.ValidateAsync(policyId, request, tenantContext.UserId, cancellationToken);
    return policy is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Customer-managed key policy was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(policy);
})
.RequirePermission(Permission.ManageTenant)
.WithName("ValidateCustomerManagedKeyPolicy");

api.MapPost("/enterprise/cui/customer-managed-key-policies/{policyId:guid}/activate", async (
    Guid policyId,
    CustomerManagedKeyValidationRequest request,
    CustomerManagedKeyPolicyService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var policy = await service.ActivateAsync(policyId, request, tenantContext.UserId, cancellationToken);
        return policy is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Customer-managed key policy was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(policy);
    }
    catch (CustomerManagedKeyPolicyValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["customerManagedKeyPolicy"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ActivateCustomerManagedKeyPolicy");

api.MapPost("/enterprise/cui/customer-managed-key-policies/{policyId:guid}/status", async (
    Guid policyId,
    CustomerManagedKeyStatusRequest request,
    CustomerManagedKeyPolicyService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var policy = await service.ChangeStatusAsync(policyId, request, tenantContext.UserId, cancellationToken);
    return policy is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Customer-managed key policy was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(policy);
})
.RequirePermission(Permission.ManageTenant)
.WithName("ChangeCustomerManagedKeyPolicyStatus");

api.MapPost("/enterprise/cui/customer-managed-key-policies/{policyId:guid}/workflow-check", async (
    Guid policyId,
    CustomerManagedKeyWorkflowRequest request,
    CustomerManagedKeyPolicyService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var decision = await service.EvaluateWorkflowAsync(policyId, request, tenantContext.UserId, cancellationToken);
    return decision is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "Customer-managed key policy was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(decision);
})
.RequirePermission(Permission.ManageTenant)
.WithName("EvaluateCustomerManagedKeyWorkflow");

api.MapPost("/enterprise/cui/access/view", async (
    CuiEnclaveOperationRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.RecordOperationAsync(request with { Operation = CuiEnclaveOperation.View }, tenantContext.UserId, cancellationToken)))
.RequirePermission(Permission.ViewEnclave)
.WithName("ViewCuiEnclaveAccess");

api.MapPost("/enterprise/cui/access/upload", async (
    CuiEnclaveOperationRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.RecordOperationAsync(request with { Operation = CuiEnclaveOperation.Upload }, tenantContext.UserId, cancellationToken)))
.RequirePermission(Permission.UploadEnclave)
.WithName("UploadCuiEnclaveAccess");

api.MapPost("/enterprise/cui/access/download", async (
    CuiEnclaveOperationRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.RecordOperationAsync(request with { Operation = CuiEnclaveOperation.Download }, tenantContext.UserId, cancellationToken)))
.RequirePermission(Permission.DownloadEnclave)
.WithName("DownloadCuiEnclaveAccess");

api.MapPost("/enterprise/cui/access/approve", async (
    CuiEnclaveOperationRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.RecordOperationAsync(request with { Operation = CuiEnclaveOperation.Approve }, tenantContext.UserId, cancellationToken)))
.RequirePermission(Permission.ApproveEnclave)
.WithName("ApproveCuiEnclaveAccess");

api.MapPost("/enterprise/cui/support-access", async (
    CuiEnclaveSupportAccessRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.RequestSupportAccessAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (CuiEnclaveAccessValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["cuiEnclaveSupportAccess"] = [exception.Message] });
    }
})
.RequirePermission(Permission.SupportEnclave)
.WithName("RequestCuiEnclaveSupportAccess");

api.MapPost("/enterprise/cui/support-access/{accessId:guid}/expire", async (
    Guid accessId,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var expired = await service.ExpireSupportAccessAsync(accessId, tenantContext.UserId, cancellationToken);
    return expired is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI enclave support access was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(expired);
})
.RequirePermission(Permission.SupportEnclave)
.WithName("ExpireCuiEnclaveSupportAccess");

api.MapPost("/enterprise/cui/exports", async (
    CuiEnclaveExportRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.CreateExportAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (CuiEnclaveAccessValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["cuiEnclaveExport"] = [exception.Message] });
    }
})
.RequirePermission(Permission.ExportEnclave)
.WithName("CreateCuiEnclaveExport");

api.MapPost("/enterprise/cui/emergency-access", async (
    CuiEnclaveEmergencyAccessRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await service.RequestEmergencyAccessAsync(request, tenantContext.UserId, cancellationToken));
    }
    catch (CuiEnclaveAccessValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["cuiEnclaveEmergencyAccess"] = [exception.Message] });
    }
})
.RequirePermission(Permission.EmergencyEnclave)
.WithName("RequestCuiEnclaveEmergencyAccess");

api.MapPost("/enterprise/cui/emergency-access/{accessId:guid}/post-access-review", async (
    Guid accessId,
    CuiEnclavePostAccessReviewRequest request,
    CuiEnclaveAccessControlService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var reviewed = await service.CompletePostAccessReviewAsync(accessId, request.Reviewer, tenantContext.UserId, cancellationToken);
    return reviewed is null
        ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI enclave emergency access was not found in the current tenant scope.", StatusCodes.Status404NotFound, "resource_not_found")
        : Results.Ok(reviewed);
})
.RequirePermission(Permission.EmergencyEnclave)
.WithName("CompleteCuiEnclaveEmergencyPostAccessReview");

api.MapPost("/tenants", async (
    CreateTenantRequest request,
    TenantService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var tenant = await service.CreateAsync(request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/tenants/{tenant.Id}", tenant);
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenant"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("CreateTenant");

api.MapGet("/tenants/{tenantId:guid}", async (
    Guid tenantId,
    TenantService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var tenant = await service.FindInCurrentTenantScopeAsync(tenantId, cancellationToken);
    return tenant is null
        ? ApiProblemDetails.Create(
            httpContext,
            "Resource not found",
            "Tenant was not found in the current tenant scope.",
            StatusCodes.Status404NotFound,
            "resource_not_found")
        : Results.Ok(tenant);
})
.RequirePermission(Permission.ViewCompanyProfile)
.WithName("GetTenant");

api.MapPatch("/tenants/{tenantId:guid}/status", async (
    Guid tenantId,
    UpdateTenantStatusRequest request,
    TenantService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var tenant = await service.UpdateStatusAsync(tenantId, request, tenantContext.UserId, cancellationToken);
        return tenant is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Tenant was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(tenant);
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenant"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("UpdateTenantStatus");

api.MapPatch("/tenants/{tenantId:guid}/data-handling-mode", async (
    Guid tenantId,
    UpdateTenantDataHandlingModeRequest request,
    TenantService service,
    IAuditEventWriter audit,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (request.DataHandlingMode is TenantDataPosture.CuiReady && !PlatformAuthorization.CanApproveCuiReadiness(httpContext.User))
        {
            await audit.WriteAsync(tenantContext.TenantId, tenantContext.UserId, Gccs.Domain.Audit.AuditAction.Rejected,
                "CuiReadyApprovalChecklist", tenantContext.TenantId.ToString(), "CUI-ready mode approval permission denied.",
                new Dictionary<string, string> { ["result"] = "failed", ["reason"] = "platform_permission_required" }, cancellationToken);
            return ApiProblemDetails.Create(httpContext, "Permission denied", "Platform readiness approval permission is required.", 403, "permission_denied");
        }

        var tenant = await service.UpdateDataHandlingModeAsync(tenantId, request, tenantContext.UserId, cancellationToken);
        return tenant is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Tenant was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(tenant);
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenantDataHandlingMode"] = [exception.Message]
        });
    }
    catch (CuiReadyApprovalChecklistValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["approvalRecordReference"] = [exception.Message]
        });
    }
    catch (SharedResponsibilityMatrixAcknowledgementException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["sharedResponsibilityMatrix"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("UpdateTenantDataHandlingMode");

api.MapGet("/tenants/{tenantId:guid}/cui-ready-checklists", async (
    Guid tenantId,
    CuiReadyApprovalChecklistService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(tenantId, cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("ListCuiReadyApprovalChecklists");

api.MapPost("/tenants/{tenantId:guid}/cui-ready-checklists", async (
    Guid tenantId,
    CuiReadyApprovalChecklistService service,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
    Results.Created(
        $"/api/tenants/{tenantId}/cui-ready-checklists",
        await service.CreateAsync(tenantId, tenantContext.UserId, cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("CreateCuiReadyApprovalChecklist");

api.MapPut("/tenants/{tenantId:guid}/cui-ready-checklists/{checklistId:guid}/items/{itemKey}", async (
    Guid tenantId,
    Guid checklistId,
    string itemKey,
    UpdateCuiReadyChecklistItemRequest request,
    CuiReadyApprovalChecklistService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var checklist = await service.UpdateItemAsync(tenantId, checklistId, itemKey, request, tenantContext.UserId, cancellationToken);
        return checklist is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Checklist item was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(checklist);
    }
    catch (CuiReadyApprovalChecklistValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["checklistItem"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("UpdateCuiReadyApprovalChecklistItem");

api.MapPost("/tenants/{tenantId:guid}/cui-ready-checklists/{checklistId:guid}/submit", async (
    Guid tenantId,
    Guid checklistId,
    CuiReadyApprovalChecklistService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var checklist = await service.SubmitForReviewAsync(tenantId, checklistId, tenantContext.UserId, cancellationToken);
        return checklist is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Checklist was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(checklist);
    }
    catch (CuiReadyApprovalChecklistValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["checklist"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("SubmitCuiReadyApprovalChecklist");

api.MapPost("/tenants/{tenantId:guid}/cui-ready-checklists/{checklistId:guid}/approve", async (
    Guid tenantId,
    Guid checklistId,
    ReviewCuiReadyChecklistRequest request,
    CuiReadyApprovalChecklistService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ReviewCuiReadyChecklistAsync(tenantId, checklistId, request, service.ApproveAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageTenant)
.RequireAuthorization(PlatformAuthorization.ApproveCuiReadinessPolicy)
.WithName("ApproveCuiReadyApprovalChecklist");

api.MapGet("/cui-readiness-evidence", async (CuiReadinessEvidenceService service, CancellationToken ct) =>
    Results.Ok(await service.ListAsync(ct)))
    .RequirePermission(Permission.ManageTenant).WithName("ListCuiReadinessEvidence");
api.MapGet("/cui-readiness-evidence/notice", async (CuiReadinessNoticeService service, CancellationToken ct) =>
    Results.Ok(await service.GetAsync(ct)))
    .RequirePermission(Permission.ManageTenant).WithName("GetCuiReadinessNotice");
api.MapPost("/cui-readiness-evidence/notice-acknowledgement", async (AcknowledgeDataHandlingNoticeRequest request,
    CuiReadinessNoticeService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.AcknowledgeAsync(request, ct)); }
    catch (DataHandlingNoticeAcknowledgementRequiredException ex)
    { return ApiProblemDetails.Create(http, "Notice acknowledgement rejected", ex.Message, 400, "notice_acknowledgement_invalid"); }
})
    .RequirePermission(Permission.ManageTenant).WithName("AcknowledgeCuiReadinessNotice");
api.MapGet("/cui-readiness-evidence/sources", async (CuiReadinessEvidenceService service, CancellationToken ct) =>
    Results.Ok(await service.SourcesAsync(ct)))
    .RequirePermission(Permission.ManageTenant).WithName("ListCuiReadinessSupportingRecords");
api.MapPost("/cui-readiness-evidence", async (RecordCuiReadinessEvidenceRequest request,
    CuiReadinessEvidenceService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.RecordAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException exception)
    { return ApiProblemDetails.Create(http, "Readiness evidence rejected", exception.Message, 400, "readiness_evidence_invalid"); }
})
    .RequirePermission(Permission.ManageTenant)
    .RequireAuthorization(PlatformAuthorization.ApproveCuiReadinessPolicy).WithName("RecordCuiReadinessEvidence");

api.MapGet("/security-incident-readiness/security-review", async ([FromServices] SecurityIncidentReadinessService service, CancellationToken ct) =>
{ var record = await service.GetSecurityAsync(ct); return record is null ? Results.Text("null", "application/json") : Results.Ok(record); }).RequirePermission(Permission.ManageTenant).WithName("GetSecurityReviewReadiness");
api.MapPut("/security-incident-readiness/security-review", async (SaveSecurityReviewRequest request, [FromServices] SecurityIncidentReadinessService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.SaveSecurityAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException ex) { return ApiProblemDetails.Create(http, "Security review rejected", ex.Message, 400, "security_review_invalid"); }
}).RequirePermission(Permission.ManageTenant).WithName("SaveSecurityReviewReadiness");
api.MapPost("/security-incident-readiness/security-review/approve", async (ApproveReadinessRecordRequest request, [FromServices] SecurityIncidentReadinessService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.ApproveSecurityAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException ex) { return ApiProblemDetails.Create(http, "Security review approval rejected", ex.Message, 400, "security_review_approval_invalid"); }
}).RequirePermission(Permission.ManageTenant).RequireAuthorization(PlatformAuthorization.ApproveCuiReadinessPolicy).WithName("ApproveSecurityReviewReadiness");
api.MapGet("/security-incident-readiness/technical", async ([FromServices] SecurityIncidentReadinessService service, CancellationToken ct) =>
{ var record = await service.GetTechnicalAsync(ct); return record is null ? Results.Text("null", "application/json") : Results.Ok(record); }).RequirePermission(Permission.ManageTenant).WithName("GetTechnicalReadiness");
api.MapPut("/security-incident-readiness/technical", async (SaveTechnicalReadinessRequest request, [FromServices] SecurityIncidentReadinessService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.SaveTechnicalAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException ex) { return ApiProblemDetails.Create(http, "Technical readiness rejected", ex.Message, 400, "technical_readiness_invalid"); }
}).RequirePermission(Permission.ManageTenant).WithName("SaveTechnicalReadiness");
api.MapPost("/security-incident-readiness/technical/approve", async (ApproveReadinessRecordRequest request, [FromServices] SecurityIncidentReadinessService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.ApproveTechnicalAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException ex) { return ApiProblemDetails.Create(http, "Technical readiness approval rejected", ex.Message, 400, "technical_readiness_approval_invalid"); }
}).RequirePermission(Permission.ManageTenant).RequireAuthorization(PlatformAuthorization.ApproveCuiReadinessPolicy).WithName("ApproveTechnicalReadiness");
api.MapGet("/security-incident-readiness/incident", async ([FromServices] SecurityIncidentReadinessService service, CancellationToken ct) =>
{ var record = await service.GetIncidentAsync(ct); return record is null ? Results.Text("null", "application/json") : Results.Ok(record); }).RequirePermission(Permission.ManageTenant).WithName("GetIncidentReadiness");
api.MapPut("/security-incident-readiness/incident", async (SaveIncidentReadinessRequest request, [FromServices] SecurityIncidentReadinessService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.SaveIncidentAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException ex) { return ApiProblemDetails.Create(http, "Incident readiness rejected", ex.Message, 400, "incident_readiness_invalid"); }
}).RequirePermission(Permission.ManageTenant).WithName("SaveIncidentReadiness");
api.MapPost("/security-incident-readiness/incident/approve", async (ApproveReadinessRecordRequest request, [FromServices] SecurityIncidentReadinessService service, HttpContext http, CancellationToken ct) =>
{
    try { return Results.Ok(await service.ApproveIncidentAsync(request, ct)); }
    catch (CuiReadyApprovalChecklistValidationException ex) { return ApiProblemDetails.Create(http, "Incident readiness approval rejected", ex.Message, 400, "incident_readiness_approval_invalid"); }
}).RequirePermission(Permission.ManageTenant).RequireAuthorization(PlatformAuthorization.ApproveCuiReadinessPolicy).WithName("ApproveIncidentReadiness");
api.MapGet("/security-incident-readiness/history", async ([FromServices] SecurityIncidentReadinessService service, CancellationToken ct) =>
    Results.Ok(await service.HistoryAsync(ct))).RequirePermission(Permission.ManageTenant).WithName("ListSecurityIncidentReadinessHistory");
api.MapGet("/security-incident-readiness/summary", async ([FromServices] SecurityIncidentReadinessService service, CancellationToken ct) =>
    Results.Ok(await service.SummaryAsync(ct))).RequirePermission(Permission.ManageTenant).WithName("GetSecurityIncidentReadinessSummary");
api.MapGet("/security-incident-readiness/evidence-options", async ([FromServices] SecurityIncidentReadinessService service, CancellationToken ct) =>
    Results.Ok(await service.ListEvidenceOptionsAsync(ct))).RequirePermission(Permission.ManageTenant).WithName("ListSecurityIncidentReadinessEvidenceOptions");

api.MapPost("/tenants/{tenantId:guid}/cui-ready-checklists/{checklistId:guid}/reject", async (
    Guid tenantId,
    Guid checklistId,
    ReviewCuiReadyChecklistRequest request,
    CuiReadyApprovalChecklistService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ReviewCuiReadyChecklistAsync(tenantId, checklistId, request, service.RejectAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageTenant)
.WithName("RejectCuiReadyApprovalChecklist");

api.MapPost("/tenants/{tenantId:guid}/cui-ready-checklists/{checklistId:guid}/supersede", async (
    Guid tenantId,
    Guid checklistId,
    ReviewCuiReadyChecklistRequest request,
    CuiReadyApprovalChecklistService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
    await ReviewCuiReadyChecklistAsync(tenantId, checklistId, request, service.SupersedeAsync, tenantContext, httpContext, cancellationToken))
.RequirePermission(Permission.ManageTenant)
.WithName("SupersedeCuiReadyApprovalChecklist");

api.MapGet("/shared-responsibility-matrix/published", async (
    SharedResponsibilityMatrixService service,
    IWebHostEnvironment environment,
    CancellationToken cancellationToken) =>
{
    try
    {
        var packageRoot = ComplianceContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
        return Results.Ok(await service.GetPublishedAsync(packageRoot, cancellationToken));
    }
    catch (SharedResponsibilityMatrixValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["sharedResponsibilityMatrix"] = exception.Errors.Count > 0 ? exception.Errors.ToArray() : [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("GetPublishedSharedResponsibilityMatrix");

api.MapGet("/data-handling-notices/published", async (
    [FromQuery] string workflowContext,
    CurrentDataHandlingNoticeService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var notice = await service.GetAsync(workflowContext, cancellationToken);
        return notice is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "No published data handling notice matched the mode and workflow context.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(notice);
    }
    catch (DataHandlingNoticeValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["dataHandlingNotice"] = exception.Errors.Count > 0 ? exception.Errors.ToArray() : [exception.Message]
        });
    }
})
.RequireAuthorization()
.WithName("GetPublishedDataHandlingNotice");

api.MapGet("/tenants/{tenantId:guid}/data-handling-notice-acknowledgements", async (
    Guid tenantId,
    [FromQuery] string workflowContext,
    CurrentDataHandlingNoticeService noticeService,
    DataHandlingNoticeAcknowledgementService acknowledgementService,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    if (tenantId != tenantContext.TenantId) return Results.NotFound();
    var notice = await noticeService.GetAsync(workflowContext, cancellationToken);
    if (notice is null)
    {
        return Results.NotFound();
    }

    return Results.Ok(await acknowledgementService.ListAsync(tenantId, tenantContext.UserId, notice,
        CurrentDataHandlingNoticeService.NormalizeWorkflow(workflowContext), cancellationToken));
})
.RequireAuthorization()
.WithName("ListDataHandlingNoticeAcknowledgements");

api.MapPost("/tenants/{tenantId:guid}/data-handling-notice-acknowledgements", async (
    Guid tenantId,
    AcknowledgeDataHandlingNoticeRequest request,
    CurrentDataHandlingNoticeService noticeService,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (tenantId != tenantContext.TenantId) return Results.NotFound();
        var acknowledgement = await noticeService.AcknowledgeAsync(request, cancellationToken);
        return Results.Created($"/api/tenants/{tenantId}/data-handling-notice-acknowledgements", acknowledgement);
    }
    catch (DataHandlingNoticeAcknowledgementRequiredException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["dataHandlingNotice"] = [exception.Message]
        });
    }
})
.RequireAuthorization()
.WithName("AcknowledgeDataHandlingNotice");

api.MapGet("/tenants/{tenantId:guid}/cui-support-escalations", async (
    Guid tenantId,
    CuiSupportEscalationService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(tenantId, cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("ListCuiSupportEscalations");

api.MapGet("/tenants/{tenantId:guid}/cui-support-escalations/report", async (
    Guid tenantId,
    CuiSupportEscalationService service,
    CancellationToken cancellationToken) =>
    Results.Ok(await service.GetReportAsync(tenantId, cancellationToken)))
.RequirePermission(Permission.ManageTenant)
.WithName("GetCuiSupportEscalationReport");

api.MapPost("/tenants/{tenantId:guid}/cui-support-escalations", async (
    Guid tenantId,
    CreateCuiSupportEscalationRequest request,
    CuiSupportEscalationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (tenantId != tenantContext.TenantId) return Results.NotFound();
        var requiredPermission = CuiEscalationAuthorization.RequiredReadPermission(request.AffectedEntityType);
        if (requiredPermission is null ||
            (!httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, requiredPermission.Value.ToString()) &&
             !httpContext.User.HasClaim(ApiSecurityExtensions.PermissionClaimType, Permission.ManageTenant.ToString())))
        {
            return ApiProblemDetails.Create(httpContext, "Permission required",
                "You do not have permission to report a concern for this content type.",
                StatusCodes.Status403Forbidden, "permission_required");
        }
        var escalation = await service.CreateAsync(tenantId, request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/tenants/{tenantId}/cui-support-escalations/{escalation.Id}", escalation);
    }
    catch (CuiSupportEscalationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cuiSupportEscalation"] = [exception.Message]
        });
    }
})
.RequireAuthorization()
.WithName("CreateCuiSupportEscalation");

api.MapPatch("/tenants/{tenantId:guid}/cui-support-escalations/{escalationId:guid}", async (
    Guid tenantId,
    Guid escalationId,
    UpdateCuiSupportEscalationRequest request,
    CuiSupportEscalationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var escalation = await service.UpdateSupportFieldsAsync(tenantId, escalationId, request, tenantContext.UserId, cancellationToken);
        return escalation is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI support escalation was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(escalation);
    }
    catch (CuiSupportEscalationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cuiSupportEscalation"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("UpdateCuiSupportEscalation");

api.MapPost("/tenants/{tenantId:guid}/cui-support-escalations/{escalationId:guid}/status", async (
    Guid tenantId,
    Guid escalationId,
    ChangeCuiSupportEscalationStatusRequest request,
    CuiSupportEscalationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var escalation = await service.ChangeStatusAsync(tenantId, escalationId, request, tenantContext.UserId, cancellationToken);
        return escalation is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI support escalation was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(escalation);
    }
    catch (CuiSupportEscalationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cuiSupportEscalation"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ChangeCuiSupportEscalationStatus");

api.MapPost("/tenants/{tenantId:guid}/cui-support-escalations/{escalationId:guid}/resolve", async (
    Guid tenantId,
    Guid escalationId,
    ResolveCuiSupportEscalationRequest request,
    CuiSupportEscalationService service,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var escalation = await service.ResolveAsync(tenantId, escalationId, request, tenantContext.UserId, cancellationToken);
        return escalation is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "CUI support escalation was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(escalation);
    }
    catch (CuiSupportEscalationValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["cuiSupportEscalation"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("ResolveCuiSupportEscalation");

api.MapGet("/tenants/{tenantId:guid}/shared-responsibility-matrix/acknowledgements", async (
    Guid tenantId,
    SharedResponsibilityMatrixService matrixService,
    SharedResponsibilityMatrixAcknowledgementService acknowledgementService,
    IWebHostEnvironment environment,
    CancellationToken cancellationToken) =>
{
    var packageRoot = ComplianceContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
    var matrix = await matrixService.GetPublishedAsync(packageRoot, cancellationToken);
    return Results.Ok(await acknowledgementService.ListAsync(tenantId, matrix, cancellationToken));
})
.RequirePermission(Permission.ManageTenant)
.WithName("ListSharedResponsibilityMatrixAcknowledgements");

api.MapPost("/tenants/{tenantId:guid}/shared-responsibility-matrix/acknowledgements", async (
    Guid tenantId,
    AcknowledgeSharedResponsibilityMatrixRequest request,
    SharedResponsibilityMatrixService matrixService,
    SharedResponsibilityMatrixAcknowledgementService acknowledgementService,
    IWebHostEnvironment environment,
    ITenantContext tenantContext,
    CancellationToken cancellationToken) =>
{
    try
    {
        var packageRoot = ComplianceContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
        var matrix = await matrixService.GetPublishedAsync(packageRoot, cancellationToken);
        var acknowledgement = await acknowledgementService.AcknowledgeAsync(tenantId, matrix, request, tenantContext.UserId, cancellationToken);
        return Results.Created($"/api/tenants/{tenantId}/shared-responsibility-matrix/acknowledgements", acknowledgement);
    }
    catch (SharedResponsibilityMatrixAcknowledgementException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["sharedResponsibilityMatrix"] = [exception.Message]
        });
    }
})
.RequirePermission(Permission.ManageTenant)
.WithName("AcknowledgeSharedResponsibilityMatrix");

api.MapGet("/tenants/{tenantId:guid}/data-handling-mode/history", async (
    Guid tenantId,
    TenantService service,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var history = await service.ListDataHandlingModeHistoryAsync(tenantId, cancellationToken);
    if (history.Count == 0)
    {
        var tenant = await service.FindInCurrentTenantScopeAsync(tenantId, cancellationToken);
        if (tenant is null)
        {
            return ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                "Tenant was not found in the current tenant scope.",
                StatusCodes.Status404NotFound,
                "resource_not_found");
        }
    }

    return Results.Ok(history);
})
.RequirePermission(Permission.ManageTenant)
.WithName("ListTenantDataHandlingModeHistory");

static async Task<IResult> ReviewSprPackageAsync(
    Guid packageId,
    EsrsReportPackageReviewRequest request,
    Func<Guid, EsrsReportPackageReviewRequest, Guid, CancellationToken, Task<EsrsReportPackageDto?>> reviewAction,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken)
{
    try
    {
        var package = await reviewAction(packageId, request, tenantContext.UserId, cancellationToken);
        return package is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "The SPR preparation package was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(package);
    }
    catch (EsrsReportPackageException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["review"] = [exception.Message] },
            title: "SAM.gov SPR package review invalid", detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
    }
    catch (EsrsReportPackageConflictException exception)
    {
        return ApiProblemDetails.Create(httpContext, "SPR package conflict", exception.Message,
            StatusCodes.Status409Conflict, "spr_package_conflict");
    }
}

static async Task<IResult> ExecuteSubscriptionTransition(
    ClaimsPrincipal user,
    HttpContext httpContext,
    Func<Guid, Task<TenantSubscriptionDto?>> transition)
{
    if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorUserId))
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Invalid platform operator identity",
            "The authenticated platform operator identity is missing or invalid.",
            StatusCodes.Status401Unauthorized,
            "invalid_platform_operator_identity");
    }

    try
    {
        var subscription = await transition(actorUserId);
        return subscription is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Tenant subscription was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(subscription);
    }
    catch (TenantSubscriptionConflictException exception)
    {
        return ApiProblemDetails.Create(
            httpContext,
            "Tenant subscription conflict",
            exception.Message,
            StatusCodes.Status409Conflict,
            "tenant_subscription_conflict");
    }
    catch (ArgumentException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["tenantSubscription"] = [exception.Message]
        });
    }
}

static async Task<IResult> ReviewCuiReadyChecklistAsync(
    Guid tenantId,
    Guid checklistId,
    ReviewCuiReadyChecklistRequest request,
    Func<Guid, Guid, ReviewCuiReadyChecklistRequest, Guid, CancellationToken, Task<CuiReadyApprovalChecklistDto?>> reviewAction,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken)
{
    try
    {
        var checklist = await reviewAction(tenantId, checklistId, request, tenantContext.UserId, cancellationToken);
        return checklist is null
            ? ApiProblemDetails.Create(httpContext, "Resource not found", "Checklist was not found.", StatusCodes.Status404NotFound, "resource_not_found")
            : Results.Ok(checklist);
    }
    catch (CuiReadyApprovalChecklistValidationException exception)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["checklist"] = [exception.Message]
        });
    }
}

static async Task<IResult> ReviewSuggestedObligationAsync(
    Guid suggestionId,
    SuggestedObligationReviewRequest request,
    Func<Guid, SuggestedObligationReviewRequest, Guid, CancellationToken, Task<SuggestedObligationDto?>> reviewAction,
    ITenantContext tenantContext,
    HttpContext httpContext,
    CancellationToken cancellationToken)
{
    try
    {
        var suggestion = await reviewAction(suggestionId, request, tenantContext.UserId, cancellationToken);
        return suggestion is null
            ? ApiProblemDetails.Create(
                httpContext,
                "Resource not found",
                $"Suggested obligation '{suggestionId}' was not found.",
                StatusCodes.Status404NotFound,
                "resource_not_found")
            : Results.Ok(suggestion);
    }
    catch (SuggestedObligationValidationException exception)
    {
        return Results.ValidationProblem(
            exception.Errors.ToDictionary(error => error.Key, error => error.Value),
            title: "Suggested obligation review invalid",
            detail: exception.Message,
            statusCode: StatusCodes.Status400BadRequest);
    }
}

if (app.Environment.IsDevelopment())
{
    api.MapPost("/dev/compliance-content/import", async (
        IComplianceContentImporter importer,
        IWebHostEnvironment environment,
        CancellationToken cancellationToken) =>
    {
        var packageRoot = ComplianceContentPackageLocator.FindPackageRoot(environment.ContentRootPath);
        var report = await importer.ImportDirectoryAsync(packageRoot, cancellationToken);

        return report.Succeeded
            ? Results.Ok(report)
            : Results.BadRequest(report);
    })
    .RequirePermission(Permission.ManageObligations)
    .WithMetadata(new SuppressAtomicMutationTransactionMetadata())
    .WithName("ImportDevelopmentComplianceContent");
}

app.Run();

public partial class Program;

internal static class AssistantAuthorization
{
    public static bool CanAsk(ClaimsPrincipal user, string? workflowContext)
    {
        var required = workflowContext?.Trim().ToLowerInvariant() switch
        {
            "obligation" => Permission.ViewObligations,
            "contract" => Permission.ViewContracts,
            "evidence" => Permission.ViewEvidence,
            "cmmc" or "ssp" or "poam" => Permission.ViewCmmc,
            "labor" => Permission.ViewReports,
            "subcontractor" => Permission.ViewSubcontractors,
            _ => (Permission?)null
        };
        return required.HasValue && Has(user, required.Value);
    }

    public static AiRetrievalSourceAccess AllowedSources(ClaimsPrincipal user)
    {
        var access = AiRetrievalSourceAccess.ComplianceLibrary;
        if (Has(user, Permission.ViewContracts)) access |= AiRetrievalSourceAccess.TenantDocument;
        if (Has(user, Permission.ViewReports)) access |= AiRetrievalSourceAccess.ApprovedReport;
        if (Has(user, Permission.ViewEvidence)) access |= AiRetrievalSourceAccess.EvidenceMetadata;
        return access;
    }

    public static IReadOnlyCollection<string> AllowedWorkflowContexts(ClaimsPrincipal user) =>
        new[] { "obligation", "contract", "evidence", "cmmc", "ssp", "poam", "labor", "subcontractor" }
            .Where(context => CanAsk(user, context))
            .ToArray();

    public static bool CanCreateAction(ClaimsPrincipal user, AssistantDraftActionType actionType) => actionType switch
    {
        AssistantDraftActionType.Task => Has(user, Permission.ManageTasks),
        AssistantDraftActionType.EvidenceRequest => Has(user, Permission.ManageEvidence),
        AssistantDraftActionType.Note => Has(user, Permission.ManageEvidence),
        AssistantDraftActionType.ReviewItem => Has(user, Permission.ManageObligations),
        _ => false
    };

    public static bool CanLinkDeliverable(ClaimsPrincipal user, AiDeliverableType deliverableType) => deliverableType switch
    {
        AiDeliverableType.Report or AiDeliverableType.CustomerDeliverable => Has(user, Permission.ManageReports),
        AiDeliverableType.Policy => Has(user, Permission.ManageObligations),
        AiDeliverableType.Ssp or AiDeliverableType.Poam => Has(user, Permission.ManageCmmc),
        _ => false
    };

    private static bool Has(ClaimsPrincipal user, Permission permission) =>
        user.HasClaim(ApiSecurityExtensions.PermissionClaimType, permission.ToString());
}

internal static class SimpleReportExportAuthorization
{
    public static Permission? RequiredPermission(string reportType) =>
        reportType.Trim().ToLowerInvariant() switch
        {
            "poam-list" or "poamlist" or "poam" => Permission.ViewCmmc,
            "evidence-inventory" or "evidenceinventory" or "evidence" => Permission.ViewEvidence,
            "audit-log" or "auditlog" or "audit" => Permission.ViewAuditLog,
            _ => null
        };
}

internal static class CuiEscalationAuthorization
{
    public static Permission? RequiredReadPermission(string? entityType) => entityType?.Trim() switch
    {
        "EvidenceItem" or "EvidenceFileVersion" or "ClassifiedNote" => Permission.ViewEvidence,
        "ContractDocument" or "ExtractionJob" => Permission.ViewContracts,
        "Report" => Permission.ViewReports,
        _ => null
    };
}

internal static class ComplianceContentPackageLocator
{
    public static string FindPackageRoot(string contentRootPath) =>
        PackageLocator.FindPackageRoot(contentRootPath, "compliance-content");
}

internal static class DemoContentPackageLocator
{
    public static string FindPackageRoot(string contentRootPath) =>
        PackageLocator.FindPackageRoot(contentRootPath, "demo-content");
}

internal static class PackageLocator
{
    public static string FindPackageRoot(string contentRootPath, string packageName)
    {
        var publishedPackagePath = Path.Combine(contentRootPath, "packages", packageName);
        if (Directory.Exists(publishedPackagePath))
        {
            return publishedPackagePath;
        }

        var current = new DirectoryInfo(contentRootPath);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "Gccs.slnx")))
        {
            current = current.Parent;
        }

        if (current is null)
        {
            throw new DirectoryNotFoundException(
                $"Could not locate package '{packageName}' from content root '{contentRootPath}'.");
        }

        return Path.Combine(current.FullName, "packages", packageName);
    }
}
