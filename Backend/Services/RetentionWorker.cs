using Backend.Configuration;

using Microsoft.Extensions.Options;

namespace Backend.Services;

// Runs in the background for the lifetime of the app and hands the retention
// sweep (archive completed cancellations, purge expired archives) to the processor.
public partial class RetentionWorker(
  IServiceScopeFactory serviceScopeFactory,
  IOptions<RetentionOptions> options,
  ILogger<RetentionWorker> logger
) : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory = serviceScopeFactory;
    private readonly RetentionOptions _options = options.Value;
    private readonly ILogger<RetentionWorker> _logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.PollIntervalSeconds));

        do
        {
            try
            {
                // A new scope per run gives each run its own AppDbContext.
                using var scope = _serviceScopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<IRetentionProcessor>();
                await processor.ProcessRetentionAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Keep the worker alive; the sweep simply runs again on the next tick.
                Log.ProcessingFailed(_logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Processing the retention sweep failed")]
        public static partial void ProcessingFailed(ILogger logger, Exception exception);
    }
}
