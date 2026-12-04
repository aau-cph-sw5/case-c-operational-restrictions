namespace Backend.Models.DTOs;

public sealed record RestrictionEventDto(
    string EventType,
    Guid RestrictionId,
    DateTime OccurredAt);
