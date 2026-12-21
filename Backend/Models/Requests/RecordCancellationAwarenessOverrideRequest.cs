namespace Backend.Models.Requests;

public sealed class RecordCancellationAwarenessOverrideRequest
{
    public Guid SignerId { get; init; }
    public string Reason { get; init; } = string.Empty;
}
