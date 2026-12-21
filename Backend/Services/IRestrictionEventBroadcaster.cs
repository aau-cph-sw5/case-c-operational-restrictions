using Backend.Models.DTOs;

namespace Backend.Services;

public interface IRestrictionEventBroadcaster
{
    void Publish(RestrictionEventDto restrictionEvent);
    IAsyncEnumerable<RestrictionEventDto> SubscribeAsync(CancellationToken cancellationToken);
}
