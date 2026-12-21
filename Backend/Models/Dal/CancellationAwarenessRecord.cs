using Backend.Models.Enums;

namespace Backend.Models.Entities;

public sealed class CancellationAwarenessRecord
{
    public Guid Id { get; init; }
    public Guid OriginalRestrictionId { get; init; }
    public Guid ImplementationSignerId { get; init; }
    public string ImplementationSignerName { get; init; } = string.Empty;
    public CancellationAwarenessOutcome Outcome { get; init; }
    public string? Reason { get; init; }
    public Guid ActorId { get; init; }
    public string ActorName { get; init; } = string.Empty;
    public DateTime OccurredAt { get; init; }
}
