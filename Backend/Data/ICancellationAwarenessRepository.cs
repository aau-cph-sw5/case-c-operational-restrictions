using Backend.Models.Entities;

namespace Backend.Data;

public interface ICancellationAwarenessRepository
{
    Task<CancellationAwarenessRecord?> GetAsync(Guid originalRestrictionId, Guid signerId);
    Task<List<CancellationAwarenessRecord>> GetByOriginalRestrictionIdAsync(Guid originalRestrictionId);
    Task<string?> GetUserNameAsync(Guid userId);
    Task AddAsync(CancellationAwarenessRecord record);
}
