using Backend.Configuration;

using Microsoft.Extensions.Options;

namespace Backend.Services;

// MET-C-020: periodically checks for due cancellation reminders.
public partial class CancellationReminderWorker(
    IServiceScopeFactory serviceScopeFactory,
    IOptions<CancellationReminderOptions> options,
    ILogger<CancellationReminderWorker> logger)
    : BackgroundService
{
    private readonly IServiceScopeFactory _serviceScopeFactory =
        serviceScopeFactory;

    private readonly CancellationReminderOptions _options =
        options.Value;

    private readonly ILogger<CancellationReminderWorker> _logger =
        logger;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromSeconds(_options.PollIntervalSeconds));

        do
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();

                var reminderService = scope.ServiceProvider
                    .GetRequiredService<CancellationReminderService>();

                await reminderService.ProcessDueRemindersAsync(
                    stoppingToken);
            }
            catch (Exception exception)
                when (exception is not OperationCanceledException)
            {
                Log.ProcessingFailed(_logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Processing cancellation reminders failed")]
        public static partial void ProcessingFailed(ILogger logger, Exception exception);
    }
}

