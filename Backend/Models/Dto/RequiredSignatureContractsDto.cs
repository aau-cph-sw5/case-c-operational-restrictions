namespace Backend.Models.DTOs;

public sealed class RequiredSignatureDto
{
    public Guid RequiresSignatureId { get; init; }
    public Guid RestrictionId { get; init; }
    public int RestrictionVersion { get; init; }
    public string Title { get; init; } = string.Empty;
    public string? Reference { get; init; }
    public DateTime StartDate { get; init; }
    public DateTime? EndDate { get; init; }
}

public sealed class RequiredSignatureOverrideEventDto
{
    public Guid Id { get; init; }
    public Guid ActorId { get; init; }
    public string ActorRole { get; init; } = string.Empty;
    public DateTime OccurredAt { get; init; }
    public string Reason { get; init; } = string.Empty;
    public int PendingCount { get; init; }
    public List<Guid> PendingRestrictionIds { get; init; } = [];
}
