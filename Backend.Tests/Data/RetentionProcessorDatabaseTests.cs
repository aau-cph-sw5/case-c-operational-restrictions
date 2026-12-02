using Backend.Data;
using Backend.Lifecycle;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Services;

using DatabaseLayer.Tests;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backend.Tests.Data;

// MET-C-023: runs against a real PostgreSQL container because the purge uses
// ExecuteDelete, which the in-memory provider cannot execute.
public class RetentionProcessorDatabaseTests(TestDatabaseFixture fixture)
    : IClassFixture<TestDatabaseFixture>
{
    [Fact]
    public async Task ProcessRetentionPurgesExpiredArchiveChainCompletelyAndKeepsUnexpiredChains()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();

        var expiredChainId = await SeedArchivedChainAsync(db, retentionUntil: DateTime.UtcNow.AddDays(-1), cancellationToken);
        var keptChainId = await SeedArchivedChainAsync(db, retentionUntil: DateTime.UtcNow.AddYears(5), cancellationToken);

        var processor = new RetentionProcessor(db, CreateService(db), TimeProvider.System, NullLogger<RetentionProcessor>.Instance);

        var (_, purged) = await processor.ProcessRetentionAsync(cancellationToken);

        Assert.Equal(1, purged);

        // Every row of the expired chain is gone: versions, signatures, files,
        // audit events, awareness records, notifications and their deliveries.
        Assert.Equal(0, await db.OperationalRestrictions
            .CountAsync(r => r.RestrictionId == expiredChainId || r.OriginalOperationalRestrictionId == expiredChainId, cancellationToken));
        Assert.Equal(0, await db.RestrictionTransitionEvents
            .CountAsync(e => e.OriginalRestrictionId == expiredChainId, cancellationToken));
        Assert.Equal(0, await db.CancellationAwarenessRecords
            .CountAsync(r => r.OriginalRestrictionId == expiredChainId, cancellationToken));
        Assert.Equal(0, await db.Set<Signature>()
            .CountAsync(s => s.OperationalRestrictionId == expiredChainId, cancellationToken));
        Assert.Equal(0, await db.Set<Backend.Models.Entities.File>()
            .CountAsync(f => f.RestrictionId == expiredChainId, cancellationToken));
        Assert.Equal(0, await db.Notifications
            .CountAsync(n => n.OperationalRestrictionId == expiredChainId, cancellationToken));

        // The chain still inside its five-year retention is untouched.
        Assert.Equal(1, await db.OperationalRestrictions
            .CountAsync(r => r.RestrictionId == keptChainId, cancellationToken));
    }

    private static OperationalRestrictionService CreateService(AppDbContext db)
    {
        var lifecycle = new RestrictionLifecycleService(
            new IRestrictionGuard[]
            {
                new StartDateIsFoundGuard(),
                new OperationalRestrictionIdIsFound(),
                new DescriptionTextIsFound(),
                new OriginatorSignatureIsFound(),
                new DutyOperationsManagerSignatureIsFound(),
                new ControlRoomSupervisorSignatureIsFound(),
                new OperatorsAreAssigned(),
                new ReturnedForChanges(),
                new CancelledRefused(),
                new OriginatorCancellationSignatureIsFound(),
                new DutyOperationsManagerCancellationSignatureIsFound(),
                new ControlRoomCancellationSignatureIsFound()
            });

        return new OperationalRestrictionService(
            lifecycle,
            new OperationalRestrictionRepository(db),
            new RestrictionTransitionEventRepository(db),
            new UnitOfWork(db),
            new SignatureService(db),
            cancellationAwarenessRepository: new CancellationAwarenessRepository(db));
    }

    // Seeds one archived chain with a full set of dependent rows: a signature,
    // a file, an audit event, a cancellation awareness record and a notification
    // with a delivery and an audit entry.
    private static async Task<Guid> SeedArchivedChainAsync(
        AppDbContext db,
        DateTime retentionUntil,
        CancellationToken cancellationToken)
    {
        var chainId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        db.Users.Add(new User
        {
            Id = userId,
            Name = "Retention Test User",
            Email = $"retention-{chainId}@example.test",
            PasswordHash = "test",
            WorkingStatus = UserWorkingStatus.AtWork
        });

        var file = new Backend.Models.Entities.File
        {
            FileId = Guid.NewGuid(),
            FileName = "evidence.pdf",
            StoragePath = "/tmp/evidence.pdf",
            RestrictionId = chainId,
            CreatedAt = now
        };
        db.Set<Backend.Models.Entities.File>().Add(file);
        db.Entry(file).Property<Guid?>("OperationalRestrictionRestrictionId").CurrentValue = chainId;

        db.OperationalRestrictions.Add(new OperationalRestriction
        {
            RestrictionId = chainId,
            OriginatorUserId = userId,
            CreatedBy = userId,
            State = RestrictionState.Archived,
            StartDate = now.AddYears(-6),
            CreatedAt = now.AddYears(-6),
            ArchivedAt = now.AddYears(-1),
            RetentionUntil = retentionUntil,
            Title = "Archived chain",
            RestrictionDescription = "Test restriction",
            CancellationDescription = "Test cancellation",
            Version = 1,
            SignatureSheet = new List<Signature>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    RequiresSignatureId = Guid.NewGuid(),
                    OperationalRestrictionId = chainId,
                    SigneeId = userId,
                    SigneeRole = "Test",
                    SignedAt = now.AddYears(-6)
                }
            }
        });

        db.RestrictionTransitionEvents.Add(new RestrictionTransitionEvent
        {
            Id = Guid.NewGuid(),
            RestrictionVersionId = chainId,
            OriginalRestrictionId = chainId,
            Action = RestrictionAction.Archive,
            FromState = RestrictionState.OutOfForce,
            ToState = RestrictionState.Archived,
            ActorId = userId,
            OccurredAt = now.AddYears(-1)
        });

        db.CancellationAwarenessRecords.Add(new CancellationAwarenessRecord
        {
            Id = Guid.NewGuid(),
            OriginalRestrictionId = chainId,
            ImplementationSignerId = userId,
            ImplementationSignerName = "Retention Test User",
            Outcome = CancellationAwarenessOutcome.Confirmed,
            ActorId = userId,
            ActorName = "Retention Test User",
            OccurredAt = now.AddYears(-1)
        });

        var notificationId = Guid.NewGuid();
        db.Notifications.Add(new Notification
        {
            Id = notificationId,
            RecipientUserId = userId,
            Type = NotificationType.SystemInfo,
            RequiresAction = false,
            OperationalRestrictionId = chainId,
            Message = "Archived",
            CreatedAt = now.AddYears(-1)
        });
        db.NotificationDeliveries.Add(new NotificationDelivery
        {
            Id = Guid.NewGuid(),
            NotificationId = notificationId,
            Status = DeliveryStatus.Sent,
            AttemptCount = 1,
            NextAttemptAt = now.AddYears(-1)
        });
        db.NotificationAuditEntries.Add(new NotificationAuditEntry
        {
            Id = Guid.NewGuid(),
            NotificationId = notificationId,
            RecipientUserId = userId,
            EventType = NotificationAuditEventType.Created,
            OccurredAt = now.AddYears(-1)
        });

        await db.SaveChangesAsync(cancellationToken);
        return chainId;
    }
}
