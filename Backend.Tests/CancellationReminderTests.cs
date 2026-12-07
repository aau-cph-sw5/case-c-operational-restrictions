using Backend.Configuration;
using Backend.Data;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Backend.Tests;

// MET-C-020: cancellation notifications and reminder scheduling.
[Collection("SignatureService")]
public sealed class CancellationReminderTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notificationService;
    private readonly CancellationReminderService _reminderService;
    private readonly TestClock _clock;

    private readonly Guid _signerA = DbSeeder.PlaceholderUserId;
    private readonly Guid _signerB = DbSeeder.AnnaId;

    public CancellationReminderTests()
    {
        _db = TestDatabase.CreateSeededContext();

        _notificationService = new NotificationService(
            _db,
            new SignatureService(_db));

        _clock = new TestClock(DateTimeOffset.UtcNow);

        _reminderService = new CancellationReminderService(
            _db,
            _notificationService,
            Options.Create(new CancellationReminderOptions
            {
                ReminderIntervalMinutes = 10,
                PollIntervalSeconds = 5
            }),
            _clock);
    }

    [Fact]
    public async Task CancellationNotifiesEveryImplementationSignerIndividually()
    {
        var (_, pending) = await SeedCancellationAsync();

        await _notificationService.NotifyRestrictionTransitionAsync(
            pending, _signerA);

        var notifications = await GetCancellationNotificationsAsync();

        Assert.Equal(2, notifications.Count);

        Assert.Equal(
            new[] { _signerA, _signerB }.OrderBy(id => id),
            notifications.Select(n => n.RecipientUserId).OrderBy(id => id));

        Assert.All(notifications, notification =>
        {
            Assert.Equal(
                NotificationType.CancellationConfirmationRequired,
                notification.Type);

            Assert.True(notification.RequiresAction);
            Assert.Null(notification.ResolvedAt);

            Assert.Equal(
                pending.RestrictionId,
                notification.OperationalRestrictionId);
        });
    }

    [Fact]
    public async Task DuplicateSignaturesDoNotCreateDuplicateNotifications()
    {
        var (_, pending) = await SeedCancellationAsync();

        await _notificationService.NotifyRestrictionTransitionAsync(
            pending, _signerA);

        var notifications = await GetCancellationNotificationsAsync();

        Assert.Single(
            notifications, n => n.RecipientUserId == _signerA);

        Assert.Single(
            notifications, n => n.RecipientUserId == _signerB);
    }

    [Fact]
    public async Task ReminderIsNotCreatedBeforeConfiguredInterval()
    {
        await SeedNotificationsAsync();

        await SetNotificationAgeAsync(9);

        var created = await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, created);

        Assert.Empty(await GetRemindersAsync());
    }

    [Fact]
    public async Task ReminderIsCreatedAfterConfiguredInterval()
    {
        await SeedNotificationsAsync();

        await SetNotificationAgeAsync(11);

        var created = await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, created);

        var reminders = await GetRemindersAsync();

        Assert.Equal(2, reminders.Count);

        Assert.All(reminders, reminder =>
        {
            Assert.True(reminder.RequiresAction);
            Assert.Null(reminder.ResolvedAt);
        });
    }

    [Fact]
    public async Task ImmediateSecondPollDoesNotCreateDuplicateReminders()
    {
        await SeedNotificationsAsync();

        await SetNotificationAgeAsync(11);

        Assert.Equal(
            2,
            await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken));

        Assert.Equal(
            0,
            await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken));

        Assert.Equal(2, (await GetRemindersAsync()).Count);
    }

    [Fact]
    public async Task OutstandingSignersReceiveRepeatedReminders()
    {
        await SeedNotificationsAsync();

        await SetNotificationAgeAsync(11);

        Assert.Equal(
            2,
            await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken));

        _clock.Advance(TimeSpan.FromMinutes(11));

        Assert.Equal(
            2,
            await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken));

        Assert.Equal(4, (await GetRemindersAsync()).Count);
    }

    [Theory]
    [InlineData(CancellationAwarenessOutcome.Confirmed)]
    [InlineData(CancellationAwarenessOutcome.Unobtainable)]
    public async Task RecordedAwarenessStopsRemindersForThatSigner(
        CancellationAwarenessOutcome outcome)
    {
        var originalId = await SeedNotificationsAsync();

        await SetNotificationAgeAsync(11);

        _db.CancellationAwarenessRecords.Add(
            new CancellationAwarenessRecord
            {
                Id = Guid.NewGuid(),
                OriginalRestrictionId = originalId,
                ImplementationSignerId = _signerA,
                ImplementationSignerName = "Test signer",
                Outcome = outcome,
                Reason = outcome == CancellationAwarenessOutcome.Unobtainable
                    ? "Signer unavailable"
                    : null,
                ActorId = _signerA,
                ActorName = "Test actor",
                OccurredAt = _clock.GetUtcNow().UtcDateTime
            });

        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var created = await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, created);

        var reminder = Assert.Single(await GetRemindersAsync());

        Assert.Equal(_signerB, reminder.RecipientUserId);

        var notifications = await GetCancellationNotificationsAsync();

        Assert.All(
            notifications.Where(n => n.RecipientUserId == _signerA),
            notification => Assert.NotNull(notification.ResolvedAt));
    }

    [Fact]
    public async Task RemindersContinueAfterCancellationApproval()
    {
        var originalId = await SeedNotificationsAsync();

        var approved = CreateRestriction(
            RestrictionState.CancellationApproved,
            originalId,
            3);

        _db.OperationalRestrictions.Add(approved);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _notificationService.NotifyRestrictionTransitionAsync(
            approved, _signerB);

        await SetNotificationAgeAsync(11);

        Assert.Equal(
            2,
            await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken));

        Assert.All(await GetRemindersAsync(), reminder =>
        {
            Assert.Equal(
                approved.RestrictionId,
                reminder.OperationalRestrictionId);
        });
    }

    [Fact]
    public async Task CompletedCancellationDoesNotCreateReminders()
    {
        var originalId = await SeedNotificationsAsync();

        var completed = CreateRestriction(
            RestrictionState.OutOfForce,
            originalId,
            3);

        _db.OperationalRestrictions.Add(completed);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _notificationService.NotifyRestrictionTransitionAsync(
            completed, _signerB);

        await SetNotificationAgeAsync(11);

        Assert.Equal(
            0,
            await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken));

        Assert.Empty(await GetRemindersAsync());
    }

    [Fact]
    public async Task ScheduleReturnsConfiguredIntervalAndNextReminder()
    {
        var originalId = await SeedNotificationsAsync();

        var notification = (await GetCancellationNotificationsAsync())
            .Single(n => n.RecipientUserId == _signerA);

        var schedule = await _reminderService.GetReminderScheduleAsync(
            originalId, _signerA, true);

        Assert.Equal(10, schedule.ReminderIntervalMinutes);

        Assert.Null(schedule.LastReminderAt);

        Assert.Equal(
            notification.CreatedAt.AddMinutes(10),
            schedule.NextReminderAt);
    }

    [Fact]
    public async Task ScheduleReturnsLastReminderAfterReminderIsCreated()
    {
        var originalId = await SeedNotificationsAsync();

        await SetNotificationAgeAsync(11);

        await _reminderService.ProcessDueRemindersAsync(TestContext.Current.CancellationToken);

        var reminder = (await GetRemindersAsync())
            .Single(n => n.RecipientUserId == _signerA);

        var schedule = await _reminderService.GetReminderScheduleAsync(
            originalId, _signerA, true);

        Assert.Equal(reminder.CreatedAt, schedule.LastReminderAt);

        Assert.Equal(
            reminder.CreatedAt.AddMinutes(10),
            schedule.NextReminderAt);
    }

    [Fact]
    public async Task ScheduleHasNoNextReminderWhenConfirmationIsCompleted()
    {
        var originalId = await SeedNotificationsAsync();

        var schedule = await _reminderService.GetReminderScheduleAsync(
            originalId, _signerA, false);

        Assert.Null(schedule.NextReminderAt);
    }

    private async Task<Guid> SeedNotificationsAsync()
    {
        var (original, pending) = await SeedCancellationAsync();

        await _notificationService.NotifyRestrictionTransitionAsync(
            pending, _signerA);

        return original.RestrictionId;
    }

    private async Task<(
        OperationalRestriction Original,
        OperationalRestriction Pending)> SeedCancellationAsync()
    {
        var original = CreateRestriction(
            RestrictionState.Active, null, 1);

        // Signer A deliberately appears twice.
        original.SignatureSheet = new[]
        {
            _signerA,
            _signerA,
            _signerB
        }
        .Select(signerId => new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = Guid.NewGuid(),
            OperationalRestrictionId = original.RestrictionId,
            SigneeId = signerId,
            SigneeRole = "Test",
            SignedAt = DateTime.UtcNow.AddMinutes(-20),
            RestrictionVersion = 1,
        })
        .ToList();

        var pending = CreateRestriction(
            RestrictionState.PendingCancellation,
            original.RestrictionId,
            2);

        _db.OperationalRestrictions.AddRange(original, pending);

        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        return (original, pending);
    }

    private OperationalRestriction CreateRestriction(
        RestrictionState state,
        Guid? originalId,
        int version)
    {
        return new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            OriginalOperationalRestrictionId = originalId,
            OriginatorUserId = _signerA,
            CreatedBy = _signerA,
            State = state,
            Version = version,
            StartDate = DateTime.UtcNow.Date,
            EndDate = DateTime.UtcNow.Date.AddDays(1),
            CreatedAt = DateTime.UtcNow,
            Title = "MET-C-020 test restriction",
            SituationDescription = "Test situation",
            RestrictionDescription = "Test restriction",
            CancellationDescription = "Test cancellation"
        };
    }

    private async Task SetNotificationAgeAsync(int minutes)
    {
        var notifications = await GetCancellationNotificationsAsync();

        foreach (var notification in notifications)
        {
            notification.CreatedAt = _clock.GetUtcNow()
                .UtcDateTime.AddMinutes(-minutes);
        }

        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private Task<List<Notification>> GetCancellationNotificationsAsync()
    {
        return _db.Notifications
            .Where(n =>
                n.Type == NotificationType.CancellationConfirmationRequired
                || n.Type == NotificationType.CancellationConfirmationReminder)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    private Task<List<Notification>> GetRemindersAsync()
    {
        return _db.Notifications
            .Where(n =>
                n.Type == NotificationType.CancellationConfirmationReminder)
            .ToListAsync(TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        _db.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan interval)
        {
            _now = _now.Add(interval);
        }
    }
}

