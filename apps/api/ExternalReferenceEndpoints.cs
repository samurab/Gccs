using System.Text.Json;
using System.Text.Json.Serialization;
using Gccs.Api.Security;
using Gccs.Application.Common;
using Gccs.Application.Evidence;
using Gccs.Domain.Identity;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Gccs.Api;

public static class ExternalReferenceEndpoints
{
    private const string Collection = "/contract-obligations/{contractClauseId:guid}/{obligationId}/external-references";
    private const int MaxBodyBytes = 2048;
    private static readonly JsonSerializerOptions StrictJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 2
    };

    public static void MapExternalReferenceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("");
        group.RequirePermission(Permission.ViewContracts);
        group.RequirePermission(Permission.ViewObligations);
        group.RequirePermission(Permission.ViewEvidence);
        // The service owns the serializable transaction and commits audit before returning a disclosure.
        group.WithMetadata(new SuppressAtomicMutationTransactionMetadata());
        group.AddEndpointFilter(HandleRequestAsync);

        var administration = group.MapGroup("/external-references/administration");
        administration.RequirePermission(Permission.ManageUsers);
        administration.MapGet("", async (HttpContext context, CancellationToken ct,
            [FromServices] EvidenceAdministration? service = null) =>
            service is null ? Error(context, 404) : Results.Ok(await service.ReadAsync(ct)))
            .WithName("GetEvidenceAdministration");
        administration.MapPost("/portal-request", async (HttpContext context, CancellationToken ct,
            [FromServices] EvidenceAdministration? service = null) =>
        {
            if (service is null) return Error(context, 404);
            var body = await ReadAsync<PortalRequest>(context.Request, ct);
            if (body == null || !ValidBinding(body.Binding) || string.IsNullOrEmpty(body.Url)) return Error(context, 400);
            await service.ChangeAsync("PortalRequested", new(body.Binding), ct, body.Url);
            return Results.NoContent();
        }).WithName("EvidencePolicyPortalRequested");
        foreach (var (route, action) in new[] {
            ("request", "Requested"), ("approve", "Approved"), ("withdraw", "Withdrawn"), ("suspend", "Suspended"),
            ("portal-approve", "PortalApproved"), ("portal-withdraw", "PortalWithdrawn"), ("portal-reject", "PortalRejected") })
        {
            administration.MapPost("/" + route, async (HttpContext context, CancellationToken ct,
                [FromServices] EvidenceAdministration? service = null) =>
            {
                if (service is null) return Error(context, 404);
                var command = await ReadAsync<PolicyCommand>(context.Request, ct);
                if (command is null || !ValidBinding(command.Binding) ||
                    (action is "Approved" or "Withdrawn" or "PortalApproved" or "PortalWithdrawn" or "PortalRejected") != command.RequestId.HasValue || command.RequestId == Guid.Empty)
                    return Error(context, 400);
                await service.ChangeAsync(action, command, ct);
                return Results.NoContent();
            }).WithName("EvidencePolicy" + action);
        }

        group.MapGet(Collection, async (Guid contractClauseId, string obligationId, HttpContext context,
            CancellationToken ct, [FromServices] ExternalReferenceService? service = null) =>
            service is null ? Error(context, 404) : Results.Ok(await service.ListAsync(contractClauseId, obligationId, ct)))
            .WithName("ListExternalReferences");

        group.MapPost(Collection, async (Guid contractClauseId, string obligationId,
            HttpContext context, CancellationToken ct, [FromServices] ExternalReferenceService? service = null) =>
        {
            if (service is null) return Error(context, 404);
            var request = await ReadAsync<CreateExternalReference>(context.Request, ct);
            if (request is null || !ValidBinding(request.PolicyBinding) || request.RequestId == Guid.Empty ||
                request.CustodianMembershipId == Guid.Empty || request.ReviewerMembershipId == Guid.Empty)
                return Error(context, 400);
            await service.CreateAsync(contractClauseId, obligationId, request, ct);
            return Results.NoContent();
        }).RequirePermission(Permission.ManageEvidence).WithName("CreateExternalReference");

        MapAction(group, "reveal-code", "RevealExternalReferenceCode");
        MapAction(group, "prepare-portal", "PrepareExternalReferencePortal");
        MapAction(group, "confirm-mapping", "ConfirmExternalReferenceMapping", Permission.ManageEvidence);
        MapAction(group, "review", "ReviewExternalReference", Permission.ApproveEvidence);
        MapAction(group, "retire", "RetireExternalReference", Permission.ManageEvidence);
    }

    private static void MapAction(RouteGroupBuilder group, string action, string name, Permission? permission = null)
    {
        var endpoint = group.MapPost("/external-references/{internalId:guid}/" + action, async (
            Guid internalId, HttpContext context, CancellationToken ct, [FromServices] ExternalReferenceService? service = null) =>
        {
            if (service is null) return Error(context, 404);
            ExternalReferenceCommand command;
            string[]? classification = null;
            if (action == "review")
            {
                var review = await ReadAsync<ExternalReferenceCommand>(context.Request, ct);
                if (review?.Outcome is not ("Reviewed" or "NeedsAttention" or "UnableToReview") ||
                    (review.Outcome == "Reviewed") != review.ReviewDueAt.HasValue)
                    return Error(context, 400);
                command = review;
            }
            else if (action == "confirm-mapping")
            {
                var mapping = await ReadAsync<MappingRequest>(context.Request, ct);
                if (mapping == null) return Error(context, 400);
                command = new(mapping.Revision, mapping.PolicyBinding);
                classification = mapping.RequirementCodes;
            }
            else
            {
                var request = await ReadAsync<RevisionRequest>(context.Request, ct);
                if (request is null) return Error(context, 400);
                command = new ExternalReferenceCommand(request.Revision, request.PolicyBinding);
            }

            if (command.Revision <= 0 || !ValidBinding(command.PolicyBinding)) return Error(context, 400);
            var result = await service.ExecuteAsync(internalId, action, command, ct, classification);
            return result is null ? Results.NoContent() : Results.Ok(result);
        }).WithName(name);

        if (permission.HasValue) endpoint.RequirePermission(permission.Value);
        else endpoint.RequireAnyPermission(Permission.ManageEvidence, Permission.ApproveEvidence);
    }

    private sealed record PortalRequest(string Binding, string Url);
    private sealed record MappingRequest(int Revision, string PolicyBinding, string[]? RequirementCodes = null);
    private sealed record RevisionRequest(int Revision, string PolicyBinding);

    private static bool ValidBinding(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigitUpper);

    // Bound chunked requests as well as those with a declared length. Never echo a parser exception or field name.
    private static async Task<T?> ReadAsync<T>(HttpRequest request, CancellationToken ct) where T : class
    {
        if (request.ContentLength is 0 or > MaxBodyBytes || request.Headers.ContainsKey("Content-Encoding") ||
            !System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(request.ContentType, out var media) ||
            !string.Equals(media.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            media.Parameters.Count > 1 || (media.Parameters.Count == 1 &&
                !string.Equals(media.CharSet?.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase)))
            return null;

        var bytes = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
        if (length > MaxBodyBytes) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(bytes.AsSpan(0, length), StrictJson);
        }
        catch (JsonException) { return null; }
    }

    private static async ValueTask<object?> HandleRequestAsync(EndpointFilterInvocationContext invocation,
        EndpointFilterDelegate next)
    {
        var context = invocation.HttpContext;
        var request = context.Request;
        // Exception handling can clear the headers already set by the shared API middleware.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
        if (request.QueryString.HasValue || (HttpMethods.IsGet(request.Method) &&
            context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody is true))
            return Error(context, 400);
        try
        {
            return await next(invocation);
        }
        catch (ExternalReferenceException ex) { return Error(context, ex.StatusCode); }
        catch (ApplicationConcurrencyException) { return Error(context, 409); }
    }

    private static IResult Error(HttpContext context, int status) => status switch
    {
        400 => ApiProblemDetails.Create(context, "Invalid request", "The request did not pass validation.", 400, "validation_failed"),
        403 => ApiProblemDetails.Create(context, "Permission denied", "This action is unavailable.", 403, "permission_denied"),
        404 => ApiProblemDetails.Create(context, "Resource not found", "The requested resource was not found.", 404, "resource_not_found"),
        409 => ApiProblemDetails.Create(context, "Conflict", "Refresh the obligation before trying again.", 409, "conflict"),
        _ => ApiProblemDetails.Create(context, "API request failed", "The request could not be completed.", 500, "api_request_failed")
    };
}
