using Backend.Configuration;
using Backend.Data;
using Backend.Models.Enums;
using Backend.Models.Requests;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Backend.Services;

// MET-C-020: creates reminders for outstanding cancellation confirmations.
public class CancellationReminderService(
    AppDbContext appDbContext,
    INotificationService notificationService,
    IOptions<CancellationReminderOptions> options,
    TimeProvider timeProvider)
{
    private readonly AppDbContext _appDbContext = appDbContext;
    private readonly INotificationService _notificationService = notificationService;
    private readonly CancellationReminderOptions _options = options.Value;
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task<int> ProcessDueRemindersAsync(
        CancellationToken cancellationToken = default)
    {
        await _notificationService
            .ResolveCompletedCancellationNotificationsAsync(
                cancellationToken);

        await _appDbContext.SaveChangesAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var interval = TimeSpan.FromMinutes(
            _options.ReminderIntervalMinutes);

        var notifications = await _appDbContext.Notifications
            .Include(n => n.OperationalRestriction)
            .Where(n =>
                n.ResolvedAt == null
                && n.RequiresAction
                && n.OperationalRestrictionId != null
                && (n.Type == NotificationType.CancellationConfirmationRequired
                    || n.Type == NotificationType.CancellationConfirmationReminder))
            .ToListAsync(cancellationToken);

        var groups = notifications
            .Where(n => n.OperationalRestriction != null)
            .GroupBy(n => new
            {
                OriginalRestrictionId =
                    n.OperationalRestriction!.OriginalOperationalRestrictionId
                    ?? n.OperationalRestriction.RestrictionId,
                n.RecipientUserId
            });

        var remindersCreated = 0;

        foreach (var group in groups)
        {
            var originalId = group.Key.OriginalRestrictionId;
            var signerId = group.Key.RecipientUserId;

            // Both Confirmed and Unobtainable count as accounted for.
            var awarenessRecorded = await _appDbContext
                .CancellationAwarenessRecords
                .AnyAsync(record =>
                    record.OriginalRestrictionId == originalId
                    && record.ImplementationSignerId == signerId,
                    cancellationToken);

            if (awarenessRecorded)
                continue;

            var latestRestriction = await _appDbContext
                .OperationalRestrictions
                .Where(r =>
                    r.RestrictionId == originalId
                    || r.OriginalOperationalRestrictionId == originalId)
                .OrderByDescending(r => r.Version)
                .FirstOrDefaultAsync(cancellationToken);

            if (latestRestriction == null
                || latestRestriction.State is not
                    (RestrictionState.PendingCancellation
                    or RestrictionState.CancellationApproved))
            {
                continue;
            }

            var latestNotification = group
                .OrderByDescending(n => n.CreatedAt)
                .First();

            var nextReminderAt =
                latestNotification.CreatedAt + interval;

            if (nextReminderAt > now)
                continue;

            _notificationService.AddNotification(
                new CreateNotificationRequest(
                    RecipientUserId: signerId,
                    Type: NotificationType.CancellationConfirmationReminder,
                    RequiresAction: true,
                    OperationalRestrictionId: latestRestriction.RestrictionId,
                    Message: $"Påmindelse: Bekræft annulleringen af driftsrestriktionen \"{latestRestriction.Title}\"."));

            remindersCreated++;
        }

        await _appDbContext.SaveChangesAsync(cancellationToken);

        return remindersCreated;
    }

    // MET-C-020: returns the reminder schedule for an implementation signer.
    public async Task<(
        DateTime? LastReminderAt,
        DateTime? NextReminderAt,
        int? ReminderIntervalMinutes)> GetReminderScheduleAsync(
            Guid originalRestrictionId,
            Guid signerId,
            bool isOutstanding)
    {
        var notifications = await _appDbContext.Notifications
            .AsNoTracking()
            .Where(n =>
                n.RecipientUserId == signerId
                && n.OperationalRestriction != null
                && (n.OperationalRestriction.RestrictionId
                        == originalRestrictionId
                    || n.OperationalRestriction.OriginalOperationalRestrictionId
                        == originalRestrictionId)
                && (n.Type == NotificationType.CancellationConfirmationRequired
                    || n.Type == NotificationType.CancellationConfirmationReminder))
            .OrderByDescending(n => n.CreatedAt)
            .ToListAsync();

        var latestNotification = notifications.FirstOrDefault();

        if (latestNotification == null)
            return (null, null, null);

        var lastReminderAt = notifications
            .FirstOrDefault(n =>
                n.Type == NotificationType.CancellationConfirmationReminder)
            ?.CreatedAt;

        DateTime? nextReminderAt = null;

        if (isOutstanding && latestNotification.ResolvedAt == null)
        {
            nextReminderAt = latestNotification.CreatedAt.AddMinutes(
                _options.ReminderIntervalMinutes);
        }

        return (
            lastReminderAt,
            nextReminderAt,
            _options.ReminderIntervalMinutes);
    }
}

