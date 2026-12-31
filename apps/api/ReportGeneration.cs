using Gccs.Api.Security;
using Gccs.Application.Reports;

namespace Gccs.Api;

internal static class ReportGeneration
{
    internal static async Task<IResult> RunAsync<T>(
        HttpContext context, Func<string?, Task<T>> generate,
        string location = "/api/reports", string missingDetail = "The report scope was not found.")
        where T : IReplayableReport?
    {
        string? key = null;
        var requireKey = context.RequestServices.GetRequiredService<IConfiguration>()
            .GetValue("Reports:RequireIdempotencyKey", true);
        if (context.Request.Headers.TryGetValue("Idempotency-Key", out var values))
        {
            key = values.Count == 1 ? values[0] : null;
            if (string.IsNullOrEmpty(key) || key.Length > 128 || key.Any(c => c is < '!' or > '~' or ','))
                return ApiProblemDetails.Create(context, "Invalid idempotency key",
                    "Supply one Idempotency-Key with 1 to 128 visible ASCII characters excluding commas.",
                    StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        }
        else if (requireKey)
        {
            return ApiProblemDetails.Create(context, "Missing idempotency key",
                "Supply an Idempotency-Key for this report and reuse it for retries.",
                StatusCodes.Status400BadRequest, "idempotency_key_required");
        }

        try
        {
            var report = await generate(key);
            if (report is null)
                return ApiProblemDetails.Create(context, "Resource not found", missingDetail,
                    StatusCodes.Status404NotFound, "resource_not_found");
            if (key is not null)
                context.Response.Headers["Idempotency-Replayed"] = report.IsReplay ? "true" : "false";
            return Results.Created($"{location}/{report.Id}", report);
        }
        catch (ReportScopeNotFoundException)
        {
            return ApiProblemDetails.Create(context, "Resource not found", missingDetail,
                StatusCodes.Status404NotFound, "resource_not_found");
        }
        catch (Exception exception) when (exception is ReportRequestConflictException or CmmcReportConflictException)
        {
            return ApiProblemDetails.Create(context, "Idempotency conflict", exception.Message,
                StatusCodes.Status409Conflict, "idempotency_conflict");
        }
    }
}
