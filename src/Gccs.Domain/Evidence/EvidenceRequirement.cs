namespace Gccs.Domain.Evidence;

// A policy explicitly selects these categories. Evidence examples never define applicability.
// Persisted bits are stable identities. Do not reorder by position or reuse retired bits.
public sealed record EvidenceRequirement(string Code, int MinimumReviews)
{
    private static readonly Dictionary<string, int> Bits = new(StringComparer.Ordinal)
    {
        ["Inspection"] = 1,
        ["Training"] = 2,
        ["CorrectiveAction"] = 4,
        ["Assessment"] = 8,
        ["ManagementApproval"] = 16
    };

    public static bool ValidPolicy(EvidenceRequirement[]? rules) =>
        rules is null || (rules.Length > 0 && rules.Length <= Bits.Count &&
            rules.All(r => r is { Code: not null, MinimumReviews: >= 1 and <= 10 } && Bits.ContainsKey(r.Code)) &&
            rules.DistinctBy(r => r.Code).Count() == rules.Length);

    public static int Applicable(IEnumerable<EvidenceRequirement> rules) =>
        rules.Aggregate(0, (mask, rule) => mask | Bits[rule.Code]);

    public static string[] Codes(int mask) =>
        Bits.Where(entry => (mask & entry.Value) != 0).Select(entry => entry.Key).ToArray();

    public static int? Select(string[]? codes, int allowed)
    {
        if (allowed == 0) return codes is null ? 0 : null;
        if (codes is not { Length: > 0 } || codes.Length > Bits.Count) return null;
        var mask = 0;
        foreach (var code in codes)
        {
            if (code == null || !Bits.TryGetValue(code, out var bit) ||
                (allowed & bit) == 0 || (mask & bit) != 0) return null;
            mask |= bit;
        }
        return mask;
    }

    public RequirementCoverage Evaluate(IEnumerable<(Guid Id, string[] Accepted)> references)
    {
        var count = references.Where(r => r.Accepted.Contains(Code)).Select(r => r.Id).Distinct().Count();
        return new(Code, MinimumReviews, count, count >= MinimumReviews);
    }
}

public sealed record RequirementCoverage(string RequirementCode, int MinimumReviews, int CurrentReviews, bool Covered);
