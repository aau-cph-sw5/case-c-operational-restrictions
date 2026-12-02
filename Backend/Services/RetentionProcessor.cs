using Backend.Data;
using Backend.Models.Entities;
using Backend.Models.Enums;

using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

// MET-C-023: archives completed cancellations that were missed and hard-deletes
// archived restriction chains once their five-year retention has expired.
// Assumes a single backend instance, like the notification delivery processor.
public partial class RetentionProcessor(
    AppDbContext appDbContext,
    IOperationalRestrictionService restrictionService,
    TimeProvider timeProvider,
    ILogger<RetentionProcessor> logger) : IRetentionProcessor
{
    private readonly AppDbContext _appDbContext = appDbContext;
    private readonly IOperationalRestrictionService _restrictionService = restrictionService;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly ILogger<RetentionProcessor> _logger = logger;

    public async Task<(int Archived, int Purged)> ProcessRetentionAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var archived = await _restrictionService.ArchiveCompletedCancellationsAsync();

        var expiredChainIds = await FindExpiredArchiveChainIdsAsync(now, cancellationToken);
        foreach (var chainId in expiredChainIds)
        {
            await PurgeChainAsync(chainId, cancellationToken);
        }

        return (archived, expiredChainIds.Count);
    }

    public async Task<List<Guid>> FindExpiredArchiveChainIdsAsync(
        DateTime now,
        CancellationToken cancellationToken = default)
    {
        var restrictions = await _appDbContext.OperationalRestrictions
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Every transition stores a new version, so only the latest version of
        // each chain decides whether the chain is archived and expired.
        return restrictions
            .GroupBy(r => r.OriginalOperationalRestrictionId ?? r.RestrictionId)
            .Select(chain => chain.MaxBy(version => version.Version)!)
            .Where(r => r.State == RestrictionState.Archived
                && r.RetentionUntil.HasValue
                && r.RetentionUntil.Value <= now)
            .Select(r => r.OriginalOperationalRestrictionId ?? r.RestrictionId)
            .ToList();
    }

    // Hard-deletes every row of the chain: all versions, their signatures and
    // files, the transition-event audit trail, cancellation awareness records
    // and notifications. This is the specified end of the five-year retention
    // (ADR 0010), so it deliberately bypasses the append-only SaveChanges guard
    // by issuing direct DELETE statements instead of tracked removals.
    private async Task PurgeChainAsync(Guid chainId, CancellationToken cancellationToken)
    {
        var versionIds = await _appDbContext.OperationalRestrictions
            .AsNoTracking()
            .Where(r => r.RestrictionId == chainId || r.OriginalOperationalRestrictionId == chainId)
            .Select(r => r.RestrictionId)
            .ToListAsync(cancellationToken);

        var notificationIds = await _appDbContext.Notifications
            .AsNoTracking()
            .Where(n => n.OperationalRestrictionId != null
                && versionIds.Contains(n.OperationalRestrictionId.Value))
            .Select(n => n.Id)
            .ToListAsync(cancellationToken);

        await using var transaction = await _appDbContext.Database.BeginTransactionAsync(cancellationToken);

        await _appDbContext.NotificationAuditEntries
            .Where(a => notificationIds.Contains(a.NotificationId))
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.NotificationDeliveries
            .Where(d => notificationIds.Contains(d.NotificationId))
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.Notifications
            .Where(n => n.OperationalRestrictionId != null
                && versionIds.Contains(n.OperationalRestrictionId.Value))
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.CancellationAwarenessRecords
            .Where(r => r.OriginalRestrictionId == chainId)
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.RestrictionTransitionEvents
            .Where(e => e.OriginalRestrictionId == chainId)
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.Set<Signature>()
            .Where(s => versionIds.Contains(s.OperationalRestrictionId))
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.Set<Backend.Models.Entities.File>()
            .Where(f => versionIds.Contains(f.RestrictionId)
                || versionIds.Contains(EF.Property<Guid>(f, "OperationalRestrictionRestrictionId")))
            .ExecuteDeleteAsync(cancellationToken);
        await _appDbContext.OperationalRestrictions
            .Where(r => r.RestrictionId == chainId || r.OriginalOperationalRestrictionId == chainId)
            .ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        Log.PurgedChain(_logger, chainId);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Purged archived restriction chain {ChainId} after its retention expired.")]
        public static partial void PurgedChain(ILogger logger, Guid chainId);
    }
}
