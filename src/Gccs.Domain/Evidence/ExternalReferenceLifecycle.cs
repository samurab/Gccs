namespace Gccs.Domain.Evidence;

public sealed record ExternalReferenceLifecycle(string State, DateOnly? DueAt)
{
    public bool RequiresMapping => State is "PendingMapping" or "NeedsAttention" or "ReconfirmationRequired";
    public bool AllowsReview => State is "MappingConfirmed" or "UnableToReview" or "Overdue";

    public ExternalReferenceLifecycle Effective(bool samePolicy, DateOnly today)
    {
        if (State == "Retired") return this;
        if (!samePolicy) return new("ReconfirmationRequired", null);
        return State == "Reviewed" && DueAt <= today ? new("Overdue", DueAt) : this;
    }

    public ExternalReferenceLifecycle? Transition(string action, string? outcome, DateOnly? dueAt, DateOnly today)
    {
        if (State == "Retired") return null;
        if (action == "review" && AllowsReview)
            return outcome switch
            {
                "Reviewed" when dueAt > today => new(outcome, dueAt),
                "NeedsAttention" or "UnableToReview" when dueAt is null => new(outcome, null),
                _ => null
            };
        if (outcome != null || dueAt != null) return null;
        return action switch
        {
            "retire" => new("Retired", null),
            "confirm-mapping" when RequiresMapping => new("MappingConfirmed", null),
            _ => null
        };
    }
}
