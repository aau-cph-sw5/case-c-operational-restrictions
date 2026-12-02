using Backend.Data;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Models.Requests;
using Backend.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backend.Tests;

// MET-C-023: automatic archiving of completed cancellations and five-year retention.
public class ArchiveRetentionTests
{
    private readonly AppDbContext _appDbContext;
    private readonly OperationalRestrictionService _service;

    public ArchiveRetentionTests()
    {
        _appDbContext = TestDatabase.CreateSeededContext();
        _service = CreateService(_appDbContext);
    }

    private static OperationalRestrictionService CreateService(AppDbContext dbContext)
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
            new OperationalRestrictionRepository(dbContext),
            new RestrictionTransitionEventRepository(dbContext),
            new UnitOfWork(dbContext),
            new SignatureService(dbContext),
            cancellationAwarenessRepository: new CancellationAwarenessRepository(dbContext));
    }

    [Fact]
    public async Task CompletedCancellationIsArchivedAutomaticallyWithFiveYearRetention()
    {
        var restrictionId = await DriveToCancellationApprovedAsync();
        await ConfirmAllAwarenessAsync(restrictionId);

        var latestId = (await _service.GetByIdAsync(restrictionId)).Id;
        var archived = await _service.ControlRoomCancellationAsync(latestId, DbSeeder.MikkelId);

        Assert.Equal(RestrictionState.Archived, archived.State);
        Assert.NotNull(archived.ArchivedAt);
        Assert.NotNull(archived.RetentionUntil);
        Assert.Equal(archived.ArchivedAt.Value.AddYears(5), archived.RetentionUntil.Value);
    }

    [Fact]
    public async Task ArchivingIsRecordedInAuditTrailWithTriggeringEvent()
    {
        var restrictionId = await DriveToCancellationApprovedAsync();
        await ConfirmAllAwarenessAsync(restrictionId);

        var latestId = (await _service.GetByIdAsync(restrictionId)).Id;
        var archived = await _service.ControlRoomCancellationAsync(latestId, DbSeeder.MikkelId);

        var archiveEvent = Assert.Single(archived.History, e => e.Action == nameof(RestrictionAction.Archive));
        Assert.Equal(RestrictionState.OutOfForce.ToString(), archiveEvent.FromState);
        Assert.Equal(RestrictionState.Archived.ToString(), archiveEvent.ToState);
        Assert.Equal(DbSeeder.MikkelId, archiveEvent.ActorId);

        // The completed cancellation itself is still in the trail, just before the archive.
        var cancellationEvent = Assert.Single(
            archived.History,
            e => e.Action == nameof(RestrictionAction.ControlRoomCancellation));
        Assert.Equal(RestrictionState.OutOfForce.ToString(), cancellationEvent.ToState);
    }

    [Fact]
    public async Task ArchivedRestrictionRemainsRetrievableInFull()
    {
        var restrictionId = await DriveToCancellationApprovedAsync();
        await ConfirmAllAwarenessAsync(restrictionId);
        var latestId = (await _service.GetByIdAsync(restrictionId)).Id;
        await _service.ControlRoomCancellationAsync(latestId, DbSeeder.MikkelId);

        var retrieved = await _service.GetByIdAsync(restrictionId, DbSeeder.LarsId);
        Assert.Equal(RestrictionState.Archived, retrieved.State);
        Assert.NotNull(retrieved.ArchivedAt);
        Assert.NotNull(retrieved.RetentionUntil);
        Assert.NotEmpty(retrieved.History);
        Assert.NotEmpty(retrieved.Signatures);

        var archive = await _service.GetArchivedRestrictionsAsync();
        var listed = Assert.Single(archive, x => (x.OriginalOperationalRestrictionId ?? x.Id) == restrictionId);
        Assert.Equal(RestrictionState.Archived, listed.State);
        Assert.NotNull(listed.RetentionUntil);
    }

    [Fact]
    public async Task ArchiveCompletedCancellationsArchivesOutOfForceRestrictionsWithoutManualAction()
    {
        var chainId = await SeedOutOfForceChainAsync();

        var archivedCount = await _service.ArchiveCompletedCancellationsAsync();

        Assert.Equal(1, archivedCount);
        var latest = await _appDbContext.OperationalRestrictions
            .Where(r => r.RestrictionId == chainId || r.OriginalOperationalRestrictionId == chainId)
            .OrderByDescending(r => r.Version)
            .FirstAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(RestrictionState.Archived, latest.State);
        Assert.NotNull(latest.ArchivedAt);
        Assert.Equal(latest.ArchivedAt.Value.AddYears(5), latest.RetentionUntil);
    }

    [Fact]
    public async Task FindExpiredArchiveChainIdsReturnsOnlyArchivedChainsPastRetention()
    {
        var expiredChainId = await SeedArchivedChainAsync(retentionUntil: DateTime.UtcNow.AddDays(-1));
        await SeedArchivedChainAsync(retentionUntil: DateTime.UtcNow.AddYears(5));
        await SeedOutOfForceChainAsync();

        var processor = new RetentionProcessor(
            _appDbContext,
            _service,
            TimeProvider.System,
            NullLogger<RetentionProcessor>.Instance);

        var expired = await processor.FindExpiredArchiveChainIdsAsync(
            DateTime.UtcNow,
            TestContext.Current.CancellationToken);

        Assert.Equal([expiredChainId], expired);
    }

    // Drives a restriction through the real lifecycle up to CancellationApproved.
    // Returns the chain id (the id of the first version); GetByIdAsync resolves
    // the latest version of the chain from it.
    private async Task<Guid> DriveToCancellationApprovedAsync()
    {
        var created = await _service.CreateRestrictionAsync(new CreateRestrictionRequest(
            CreatedBy: DbSeeder.PlaceholderUserId,
            Title: "Archive test",
            StartDate: DateTime.UtcNow.AddDays(1),
            EndDate: DateTime.UtcNow.AddDays(2),
            SituationDescription: "Situation details",
            RestrictionDescription: "Restriction details",
            CancellationDescription: "Cancellation details"));

        var chainId = created.Id;
        var id = created.Id;
        await _service.SignOriginatorAndAdvanceToPendingApprovalAsync(id, DbSeeder.PlaceholderUserId);
        // Each transition creates a new version row, so follow the latest version id.
        id = (await _service.GetByIdAsync(id)).Id;
        var approved = await _service.ApproveRestrictionAsync(id, DbSeeder.AnnaId);
        await _service.SignControlRoomSupervisorApprovalAsync(approved.Id, DbSeeder.MikkelId);
        id = (await _service.GetByIdAsync(approved.Id)).Id;
        var pending = await _service.StartCancellationAsync(id, DbSeeder.PlaceholderUserId);
        await _service.ApproveCancellationAsync(pending.Id, DbSeeder.AnnaId);

        return chainId;
    }

    // The implementation signers are the originator, the Duty Operations Manager
    // and the Control Room Supervisor who signed on the way to Active.
    private async Task ConfirmAllAwarenessAsync(Guid restrictionId)
    {
        foreach (var signerId in new[]
                 {
                     DbSeeder.PlaceholderUserId, DbSeeder.AnnaId, DbSeeder.MikkelId
                 })
        {
            await _service.ConfirmCancellationAwarenessAsync(restrictionId, signerId);
        }
    }

    // Seeds a chain whose latest version is OutOfForce, as if the final
    // cancellation signature completed before automatic archiving existed.
    private async Task<Guid> SeedOutOfForceChainAsync()
    {
        var chainId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        await _appDbContext.OperationalRestrictions.AddAsync(new OperationalRestriction
        {
            RestrictionId = chainId,
            OriginatorUserId = DbSeeder.PlaceholderUserId,
            CreatedBy = DbSeeder.PlaceholderUserId,
            State = RestrictionState.Active,
            StartDate = now,
            CreatedAt = now,
            Title = "Out of force chain",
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
                    SigneeId = DbSeeder.MikkelId,
                    SigneeRole = "Test",
                    SignedAt = now.AddMinutes(-10)
                }
            }
        });

        var outOfForceVersionId = Guid.NewGuid();
        await _appDbContext.OperationalRestrictions.AddAsync(new OperationalRestriction
        {
            RestrictionId = outOfForceVersionId,
            OriginalOperationalRestrictionId = chainId,
            OriginatorUserId = DbSeeder.PlaceholderUserId,
            CreatedBy = DbSeeder.MikkelId,
            State = RestrictionState.OutOfForce,
            StartDate = now,
            CreatedAt = now,
            Title = "Out of force chain",
            RestrictionDescription = "Test restriction",
            CancellationDescription = "Test cancellation",
            Version = 2
        });

        await _appDbContext.RestrictionTransitionEvents.AddAsync(new RestrictionTransitionEvent
        {
            Id = Guid.NewGuid(),
            RestrictionVersionId = outOfForceVersionId,
            OriginalRestrictionId = chainId,
            Action = RestrictionAction.ControlRoomCancellation,
            FromState = RestrictionState.CancellationApproved,
            ToState = RestrictionState.OutOfForce,
            ActorId = DbSeeder.MikkelId,
            OccurredAt = now
        });

        await _appDbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        return chainId;
    }

    private async Task<Guid> SeedArchivedChainAsync(DateTime retentionUntil)
    {
        var chainId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        await _appDbContext.OperationalRestrictions.AddAsync(new OperationalRestriction
        {
            RestrictionId = chainId,
            OriginatorUserId = DbSeeder.PlaceholderUserId,
            CreatedBy = DbSeeder.PlaceholderUserId,
            State = RestrictionState.Archived,
            StartDate = now.AddYears(-6),
            CreatedAt = now.AddYears(-6),
            ArchivedAt = now.AddYears(-1),
            RetentionUntil = retentionUntil,
            Title = "Archived chain",
            RestrictionDescription = "Test restriction",
            CancellationDescription = "Test cancellation",
            Version = 1
        });

        await _appDbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        return chainId;
    }
}
