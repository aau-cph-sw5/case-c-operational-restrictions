namespace Backend.Models.DTOs;

public sealed class CancellationAwarenessStatusDto
{
    public Guid SignerId { get; init; }
    public string SignerName { get; init; } = string.Empty;
    public string Status { get; init; } = "Pending";
    public string? Reason { get; init; }
    public Guid? RecordedByUserId { get; init; }
    public string? RecordedByName { get; init; }
    public DateTime? RecordedAt { get; init; }
}
