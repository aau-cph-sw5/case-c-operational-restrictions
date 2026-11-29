using Backend.Exceptions;
using Backend.Models.Entities;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Backend.Data;

public sealed class CancellationAwarenessRepository : ICancellationAwarenessRepository
{
    private readonly AppDbContext _context;

    public CancellationAwarenessRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<CancellationAwarenessRecord?> GetAsync(Guid originalRestrictionId, Guid signerId)
    {
        return _context.CancellationAwarenessRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(record =>
                record.OriginalRestrictionId == originalRestrictionId
                && record.ImplementationSignerId == signerId);
    }

    public Task<List<CancellationAwarenessRecord>> GetByOriginalRestrictionIdAsync(Guid originalRestrictionId)
    {
        return _context.CancellationAwarenessRecords
            .AsNoTracking()
            .Where(record => record.OriginalRestrictionId == originalRestrictionId)
            .OrderBy(record => record.OccurredAt)
            .ToListAsync();
    }

    public Task<string?> GetUserNameAsync(Guid userId)
    {
        return _context.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.Name)
            .SingleOrDefaultAsync();
    }

    public async Task AddAsync(CancellationAwarenessRecord record)
    {
        await _context.CancellationAwarenessRecords.AddAsync(record);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_CancellationAwarenessRecords_Restriction_Signer"
            })
        {
            throw new CancellationAwarenessAlreadyRecordedException(
                record.ImplementationSignerId,
                exception);
        }
    }
}
