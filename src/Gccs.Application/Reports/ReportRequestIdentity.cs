using System.Security.Cryptography;
using System.Text.Json;

namespace Gccs.Application.Reports;

public sealed record ReportRequestIdentity(string Key, string Fingerprint)
{
    public static ReportRequestIdentity? From(string? key, object inputs) =>
        key is null ? null : new(key, Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(inputs))));
}

public interface IReplayableReport
{
    Guid Id { get; }
    bool IsReplay { get; }
}

public sealed class ReportScopeNotFoundException : Exception;

public sealed class ReportRequestConflictException() : InvalidOperationException(
    "The idempotency key was already used for a different report request.");
