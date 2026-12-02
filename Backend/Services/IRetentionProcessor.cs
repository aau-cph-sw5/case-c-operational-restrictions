namespace Backend.Services;

public interface IRetentionProcessor
{
    // Archives cancellations that completed without being archived and purges
    // archives whose retention has expired. Returns the number of restrictions
    // archived and the number of chains purged.
    Task<(int Archived, int Purged)> ProcessRetentionAsync(CancellationToken cancellationToken);

    // The original ids of the restriction chains whose latest version is
    // archived and whose five-year retention deadline has passed.
    Task<List<Guid>> FindExpiredArchiveChainIdsAsync(DateTime now, CancellationToken cancellationToken = default);
}
