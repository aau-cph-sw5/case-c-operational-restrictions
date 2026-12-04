namespace Backend.Models.Entities;

public sealed class RequiredSignatureOverrideEvent
{
    public Guid Id { get; init; }
    public Guid ActorId { get; init; }
    public string ActorRole { get; init; } = string.Empty;
    public DateTime OccurredAt { get; init; }
    public string Reason { get; init; } = string.Empty;
    public int PendingCount { get; init; }
    public string PendingRestrictionIds { get; init; } = "[]";
}
