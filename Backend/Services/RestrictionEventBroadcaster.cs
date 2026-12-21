using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

using Backend.Models.DTOs;

namespace Backend.Services;

public class RestrictionEventBroadcaster : IRestrictionEventBroadcaster
{
    private const int ChannelCapacity = 64;
    private readonly ConcurrentDictionary<Guid, Channel<RestrictionEventDto>> _subscribers = new();

    public void Publish(RestrictionEventDto restrictionEvent)
    {
        foreach (var channel in _subscribers.Values)
        {
            channel.Writer.TryWrite(restrictionEvent);
        }
    }

    public async IAsyncEnumerable<RestrictionEventDto> SubscribeAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var subscriberId = Guid.NewGuid();
        var channel = Channel.CreateBounded<RestrictionEventDto>(
            new BoundedChannelOptions(ChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

        _subscribers[subscriberId] = channel;

        try
        {
            await foreach (var restrictionEvent in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return restrictionEvent;
            }
        }
        finally
        {
            _subscribers.TryRemove(subscriberId, out _);
            channel.Writer.TryComplete();
        }
    }
}
