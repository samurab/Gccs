namespace Gccs.Infrastructure.Persistence.Models;

// Durable bell item and email outbox. No addresses, names, destinations or evidence identifiers.
public sealed class EvidenceNotice
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid MembershipId { get; set; }
    public long PolicySequence { get; set; }
    public Guid EventId { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? Deadline { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string EmailState { get; set; } = "";
}
