using Backend.Data;
using Backend.Exceptions;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Models.Requests;
using Backend.Services;

namespace Backend.Tests;

public class OperationalRestrictionServiceTests
{
    private static OperationalRestrictionService CreateService(
    FakeOperationalRestrictionRepository repository,
    FakeRestrictionTransitionEventRepository? eventRepository = null,
    IUserRepository? userRepository = null)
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
            new CancelledRefused()
            });

        return new OperationalRestrictionService(
            lifecycle,
            repository,
            eventRepository ?? new FakeRestrictionTransitionEventRepository(),
            new FakeUnitOfWork(),
            new FakeSignatureService(),
            userRepository: userRepository);
    }

    internal sealed class FakeSignatureService : ISignatureService
    {
        private readonly List<Signature> _signatures = new();

        public Task<T> RunExclusiveAsync<T>(Func<Task<T>> signingAction, CancellationToken cancellationToken = default) =>
            signingAction();

        public Task<Signature?> FindSignatureAsync(Guid attemptKey, Guid signerUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_signatures.FirstOrDefault(signature =>
                signature.AttemptKey == attemptKey && signature.SigneeId == signerUserId));

        public Signature SignOriginator(Guid operationalRestrictionId, Guid signerUserId, SigningContext? signingContext = null) =>
            CreateSignature(operationalRestrictionId, signerUserId, "Originator");

        public Signature? GetOriginatorSignature(Guid operationalRestrictionId) =>
            _signatures.FirstOrDefault(signature =>
                signature.OperationalRestrictionId == operationalRestrictionId
                && signature.SigneeRole == "Originator");

        public Signature SignDutyOperationsManager(Guid operationalRestrictionId, Guid signerUserId) =>
            CreateSignature(operationalRestrictionId, signerUserId, "DutyOperationsManager");

        public Signature SignControlRoomSupervisor(Guid operationalRestrictionId, Guid signerUserId, SigningContext? signingContext = null) =>
            CreateSignature(operationalRestrictionId, signerUserId, "ControlroomSupervisor");

        public bool HasRole(Guid userId, string roleName) => false;

        public List<Guid> GetAtWorkAndOffWorkUserIds() => new();

        public void DiscardUnpersistedSignature(Signature signature) => _signatures.Remove(signature);

        private Signature CreateSignature(Guid restrictionId, Guid signerId, string role)
        {
            var signature = new Signature
            {
                Id = Guid.NewGuid(),
                RequiresSignatureId = Guid.NewGuid(),
                OperationalRestrictionId = restrictionId,
                SigneeId = signerId,
                RestrictionVersion = 0,
                SigneeRole = role,
                SignedAt = DateTime.UtcNow
            };
            _signatures.Add(signature);
            return signature;
        }

        public Signature SignCancellation(Guid operationalRestrictionId, Guid signerUserId, string? requiredRole)
        {
            throw new NotImplementedException();
        }
    }

    private static Task<OperationalRestrictionDto> CreateDraftAsync(
        OperationalRestrictionService service,
        Guid creator,
        string description = "Maintenance work")
    {
        return service.CreateRestrictionAsync(
            new CreateRestrictionRequest(
                CreatedBy: creator,
                Title: "Maintenance work",
                StartDate: DateTime.UtcNow,
                EndDate: DateTime.UtcNow.AddHours(8),
                SituationDescription: "Situation details",
                RestrictionDescription: description,
                CancellationDescription: "Cancellation details"
            ));
    }

    [Fact]
    public async Task EditRestrictionCreatesNewVersionAndLeavesOriginalUntouched()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var creator = Guid.NewGuid();
        var created = await CreateDraftAsync(service, creator);
        var originalSignature = new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = Guid.NewGuid(),
            OperationalRestrictionId = created.Id,
            SigneeId = creator,
            RestrictionVersion = 0,
            SigneeRole = "Originator",
            SignedAt = DateTime.UtcNow
        };
        repo.Restrictions.Single(r => r.RestrictionId == created.Id)
            .SignatureSheet.Add(originalSignature);

        // Act
        var startDate = DateTime.UtcNow.AddDays(1);
        var endDate = DateTime.UtcNow.AddDays(2);
        var updated = await service.EditRestrictionAsync(
            created.Id,
            new UpdateRestrictionRequest(
                Title: "Updated title",
                Reference: "REF-2026-001",
                StartDate: startDate,
                EndDate: endDate,
                SituationDescription: "Situation updated",
                RestrictionDescription: "Maintenance work (updated)",
                CancellationDescription: "Cancellation updated"),
            creator);

        // Assert
        Assert.Equal(2, repo.Restrictions.Count);

        var original = repo.Restrictions.Single(
            r => r.RestrictionId == created.Id);
        Assert.Null(original.OriginalOperationalRestrictionId);
        Assert.Equal(0, original.Version);
        Assert.Equal("Maintenance work", original.RestrictionDescription);
        Assert.Equal(creator, original.CreatedBy);

        var clone = repo.Restrictions.Single(
            r => r.RestrictionId != created.Id);
        Assert.Equal(created.Id, clone.OriginalOperationalRestrictionId);
        Assert.Equal(1, clone.Version);
        Assert.Equal("Updated title", clone.Title);
        Assert.Equal("REF-2026-001", clone.Reference);
        Assert.Equal("Situation updated", clone.SituationDescription);
        Assert.Equal("Maintenance work (updated)", clone.RestrictionDescription);
        Assert.Equal("Cancellation updated", clone.CancellationDescription);
        Assert.Equal(startDate, clone.StartDate);
        Assert.Equal(endDate, clone.EndDate);
        Assert.Equal(creator, clone.CreatedBy);
        Assert.Equal(RestrictionState.Draft, clone.State);
        Assert.Empty(clone.SignatureSheet);
        Assert.Contains(originalSignature, original.SignatureSheet);

        Assert.Equal(clone.RestrictionId, updated.Id);
        Assert.Equal("Updated title", updated.Title);

        Assert.False(repo.UpdateWasCalled);
    }

    [Fact]
    public async Task EditRestrictionThrowsWhenActorIsNotOriginator()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var creator = Guid.NewGuid();
        var created = await CreateDraftAsync(service, creator);

        // Act & Assert
        await Assert.ThrowsAsync<NotOriginatorException>(() => service.EditRestrictionAsync(
            created.Id,
            new UpdateRestrictionRequest(
                Title: "Updated title",
                StartDate: DateTime.UtcNow,
                SituationDescription: "Situation updated",
                RestrictionDescription: "Maintenance work (updated)",
                CancellationDescription: "Cancellation updated"),
            Guid.NewGuid()));

        Assert.Single(repo.Restrictions);
    }

    [Fact]
    public async Task EditRestrictionThrowsWhenRestrictionIsNotDraft()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var creator = Guid.NewGuid();
        var created = await CreateDraftAsync(service, creator);
        await service.SubmitForApprovalAsync(created.Id, creator);

        // Act & Assert
        await Assert.ThrowsAsync<OperationalRestrictionNotSignableException>(() => service.EditRestrictionAsync(
            created.Id,
            new UpdateRestrictionRequest(
                Title: "Updated title",
                StartDate: DateTime.UtcNow,
                SituationDescription: "Situation updated",
                RestrictionDescription: "Maintenance work (updated)",
                CancellationDescription: "Cancellation updated"),
            creator));
    }

    [Fact]
    public async Task EditRestrictionThrowsOnInvalidPeriod()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var creator = Guid.NewGuid();
        var created = await CreateDraftAsync(service, creator);

        var startDate = DateTime.UtcNow.AddDays(2);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidRestrictionPeriodException>(() => service.EditRestrictionAsync(
            created.Id,
            new UpdateRestrictionRequest(
                Title: "Updated title",
                StartDate: startDate,
                EndDate: startDate.AddHours(-1),
                SituationDescription: "Situation updated",
                RestrictionDescription: "Maintenance work (updated)",
                CancellationDescription: "Cancellation updated"),
            creator));

        Assert.Single(repo.Restrictions);
    }

    [Fact]
    public async Task TransitionCreatesNewVersionWithNewStateAndLeavesOldVersionUntouched()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var creator = Guid.NewGuid();
        var created = await CreateDraftAsync(service, creator);
        var originalSignature = new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = Guid.NewGuid(),
            OperationalRestrictionId = created.Id,
            SigneeId = creator,
            RestrictionVersion = 0,
            SigneeRole = "Originator",
            SignedAt = DateTime.UtcNow
        };
        repo.Restrictions.Single(r => r.RestrictionId == created.Id)
            .SignatureSheet.Add(originalSignature);

        // Act
        var submitted = await service.SubmitForApprovalAsync(
            created.Id,
            creator);

        // Assert
        Assert.Equal(2, repo.Restrictions.Count);

        var original = repo.Restrictions.Single(
            r => r.RestrictionId == created.Id);
        Assert.Equal(RestrictionState.Draft, original.State);
        Assert.Equal(0, original.Version);
        Assert.Null(original.OriginalOperationalRestrictionId);

        Assert.NotEqual(created.Id, submitted.Id);
        Assert.Equal(created.Id, submitted.OriginalOperationalRestrictionId);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, submitted.State);
        Assert.Equal(1, repo.Restrictions.Single(
            r => r.RestrictionId == submitted.Id).Version);
        Assert.Contains(
            repo.Restrictions.Single(r => r.RestrictionId == submitted.Id).SignatureSheet,
            signature => signature.RestrictionVersion == 0);

        Assert.False(repo.UpdateWasCalled);
    }

    [Fact]
    public async Task RestrictionCanBeDrivenFromDraftToActive()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var originator = Guid.NewGuid();
        var dutyOperationsManager = Guid.NewGuid();
        var controlRoomSupervisor = Guid.NewGuid();

        // Act
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);
        var returned = await service.ReturnForChangesAsync(submitted.Id, dutyOperationsManager, "Add track section");
        var resubmittedDraft = await service.ResubmitRestrictionAsync(returned.Id, originator);
        var submittedAgain = await service.SubmitForApprovalAsync(resubmittedDraft.Id, originator);
        var approved = await service.ApproveRestrictionAsync(submittedAgain.Id, dutyOperationsManager);
        var active = await service.ActivateRestrictionAsync(approved.Id, controlRoomSupervisor);

        // Assert
        Assert.Equal(RestrictionState.Draft, draft.State);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, submitted.State);
        Assert.Equal(RestrictionState.ReturnedForChanges, returned.State);
        Assert.Equal(RestrictionState.Draft, resubmittedDraft.State);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, submittedAgain.State);
        Assert.Equal(RestrictionState.PendingControlRoomSupervisorApproval, approved.State);
        Assert.Equal(RestrictionState.Active, active.State);

        Assert.Equal(7, repo.Restrictions.Single(
            r => r.RestrictionId == active.Id).Version);
        Assert.Equal(controlRoomSupervisor, active.CreatedBy);
        Assert.Equal(8, repo.Restrictions.Count);
    }

    [Fact]
    public async Task DenyMovesRestrictionToCancelledRefusedAndStoresReason()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);
        var originator = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);

        // Act
        var denied = await service.DenyRestrictionAsync(
            submitted.Id, Guid.NewGuid(), "Wrong track section");

        // Assert
        Assert.Equal(RestrictionState.CancelledRefused, denied.State);
        Assert.Equal("Wrong track section", denied.ReviewDescription);
    }

    [Fact]
    public async Task ReturnForChangesStoresReviewerAndReason()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);
        var originator = Guid.NewGuid();
        var reviewer = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);

        // Act
        var returned = await service.ReturnForChangesAsync(
            submitted.Id, reviewer, "Add track section");

        // Assert
        Assert.Equal(RestrictionState.ReturnedForChanges, returned.State);
        Assert.Equal(reviewer, returned.ReviewerId);
        Assert.Equal("Add track section", returned.ReviewDescription);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ReturnForChangesWithoutReasonIsRefused(string reason)
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var events = new FakeRestrictionTransitionEventRepository();
        var service = CreateService(repo, events);
        var originator = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ReturnForChangesAsync(submitted.Id, Guid.NewGuid(), reason));

        // Assert
        Assert.Contains("ReturnedForChanges", exception.Message);
        Assert.Equal(2, repo.Restrictions.Count);
        Assert.Equal(2, events.Events.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DenyWithoutReasonIsRefused(string reason)
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var events = new FakeRestrictionTransitionEventRepository();
        var service = CreateService(repo, events);
        var originator = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.DenyRestrictionAsync(submitted.Id, Guid.NewGuid(), reason));

        // Assert
        Assert.Contains("CancelledRefused", exception.Message);
        Assert.Equal(2, repo.Restrictions.Count);
        Assert.Equal(2, events.Events.Count);
    }

    [Fact]
    public async Task EditRestrictionOnReturnedForChangesKeepsStateAndReviewComment()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var originator = Guid.NewGuid();
        var reviewer = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);
        var returned = await service.ReturnForChangesAsync(submitted.Id, reviewer, "Add track section");

        // Act
        var updated = await service.EditRestrictionAsync(
            returned.Id,
            new UpdateRestrictionRequest(
                Title: "Updated title",
                StartDate: DateTime.UtcNow,
                SituationDescription: "Situation updated",
                RestrictionDescription: "Maintenance work (updated)",
                CancellationDescription: "Cancellation updated"),
            originator);

        // Assert: the new version stays ReturnedForChanges with the comment,
        // and can still be signed straight back into the approval queue.
        Assert.Equal(RestrictionState.ReturnedForChanges, updated.State);
        Assert.Equal(reviewer, updated.ReviewerId);
        Assert.Equal("Add track section", updated.ReviewDescription);
        Assert.Equal("Updated title", updated.Title);

        await service.SignOriginatorAndAdvanceToPendingApprovalAsync(updated.Id, originator);

        var latest = await service.GetByIdAsync(returned.Id);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, latest.State);
    }

    [Fact]
    public async Task SignOriginatorFromReturnedForChangesResubmitsForApproval()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var events = new FakeRestrictionTransitionEventRepository();
        var service = CreateService(repo, events);

        var originator = Guid.NewGuid();
        var reviewer = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);
        var returned = await service.ReturnForChangesAsync(submitted.Id, reviewer, "Add track section");

        // Act
        var signature = await service.SignOriginatorAndAdvanceToPendingApprovalAsync(returned.Id, originator);

        // Assert
        Assert.Equal(originator, signature.SigneeId);

        var latest = await service.GetByIdAsync(returned.Id);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, latest.State);
        Assert.Contains(latest.Signatures, s => s.SigneeId == originator);

        var resubmitEvent = events.Events[^1];
        Assert.Equal(RestrictionAction.ResubmitForApproval, resubmitEvent.Action);
        Assert.Equal(RestrictionState.ReturnedForChanges, resubmitEvent.FromState);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, resubmitEvent.ToState);
        Assert.Equal(originator, resubmitEvent.ActorId);
    }

    [Fact]
    public async Task SignOriginatorFromPendingStateIsRefused()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var originator = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);

        // Act & Assert
        await Assert.ThrowsAsync<OperationalRestrictionNotSignableException>(
            () => service.SignOriginatorAndAdvanceToPendingApprovalAsync(submitted.Id, originator));

        Assert.Equal(2, repo.Restrictions.Count);
    }

    [Fact]
    public async Task HistoryEntriesIncludeActorNameWhenUserRepositoryIsAvailable()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(
            repo,
            userRepository: new UserRepository(TestDatabase.CreateSeededContext()));

        var created = await CreateDraftAsync(service, DbSeeder.OliviaId);

        // Act
        var loaded = await service.GetByIdAsync(created.Id);

        // Assert
        var entry = Assert.Single(loaded.History);
        Assert.Equal(DbSeeder.OliviaId, entry.ActorId);
        Assert.Equal("Olivia Originator", entry.ActorName);
    }

    [Fact]
    public async Task HistoryEntriesFallBackToActorIdWhenNoUserRepository()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);

        var created = await CreateDraftAsync(service, DbSeeder.OliviaId);

        // Act
        var loaded = await service.GetByIdAsync(created.Id);

        // Assert
        var entry = Assert.Single(loaded.History);
        Assert.Equal(DbSeeder.OliviaId, entry.ActorId);
        Assert.Null(entry.ActorName);
    }

    [Fact]
    public async Task EveryTransitionEmitsAuditEventWithActorAndStates()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var events = new FakeRestrictionTransitionEventRepository();
        var service = CreateService(repo, events);

        var originator = Guid.NewGuid();
        var dutyOperationsManager = Guid.NewGuid();

        // Act
        var draft = await CreateDraftAsync(service, originator);
        var submitted = await service.SubmitForApprovalAsync(draft.Id, originator);
        var approved = await service.ApproveRestrictionAsync(submitted.Id, dutyOperationsManager);

        // Assert
        Assert.Equal(4, events.Events.Count);
        Assert.All(events.Events, e => Assert.Equal(draft.Id, e.OriginalRestrictionId));

        var created = events.Events[0];
        Assert.Equal(RestrictionAction.CreateDraft, created.Action);
        Assert.Null(created.FromState);
        Assert.Equal(RestrictionState.Draft, created.ToState);
        Assert.Equal(originator, created.ActorId);
        Assert.Equal(draft.Id, created.RestrictionVersionId);

        var submittedEvent = events.Events[1];
        Assert.Equal(RestrictionAction.PendingDutyOperationsManagerApproval, submittedEvent.Action);
        Assert.Equal(RestrictionState.Draft, submittedEvent.FromState);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, submittedEvent.ToState);
        Assert.Equal(originator, submittedEvent.ActorId);
        Assert.Equal(submitted.Id, submittedEvent.RestrictionVersionId);

        var approvedEvent = events.Events[2];
        Assert.Equal(RestrictionAction.Approved, approvedEvent.Action);
        Assert.Equal(RestrictionState.PendingDutyOperationsManagerApproval, approvedEvent.FromState);
        Assert.Equal(RestrictionState.Approved, approvedEvent.ToState);
        Assert.Equal(dutyOperationsManager, approvedEvent.ActorId);

        var pendingImplementationEvent = events.Events[3];
        Assert.Equal(RestrictionAction.PendingControlRoomSupervisorApproval, pendingImplementationEvent.Action);
        Assert.Equal(RestrictionState.Approved, pendingImplementationEvent.FromState);
        Assert.Equal(RestrictionState.PendingControlRoomSupervisorApproval, pendingImplementationEvent.ToState);
        Assert.Equal(dutyOperationsManager, pendingImplementationEvent.ActorId);
        Assert.Equal(approved.Id, pendingImplementationEvent.RestrictionVersionId);
    }

    [Fact]
    public async Task RefusedTransitionNamesGuardAndEmitsNoEvent()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var events = new FakeRestrictionTransitionEventRepository();
        var service = CreateService(repo, events);
        var originator = Guid.NewGuid();
        var draft = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            OriginatorUserId = originator,
            State = RestrictionState.Draft,
            Title = "Maintenance work",
            SituationDescription = "Situation details",
            RestrictionDescription = "",
            CancellationDescription = "Cancellation details",
            StartDate = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
        };
        await repo.AddAsync(draft);
        await events.AddAsync(new RestrictionTransitionEvent
        {
            Id = Guid.NewGuid(),
            RestrictionVersionId = draft.RestrictionId,
            OriginalRestrictionId = draft.RestrictionId,
            Action = RestrictionAction.CreateDraft,
            FromState = null,
            ToState = RestrictionState.Draft,
            ActorId = originator,
            OccurredAt = DateTime.UtcNow
        });

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SubmitForApprovalAsync(draft.RestrictionId, originator));

        // Assert
        Assert.Contains("DescriptionTextIsFound", exception.Message);
        Assert.Single(events.Events);
        Assert.Single(repo.Restrictions);
    }

    [Fact]
    public async Task TransitionFromWrongStateIsRefused()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);
        var draft = await CreateDraftAsync(service, Guid.NewGuid());

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ActivateRestrictionAsync(draft.Id, Guid.NewGuid()));
        Assert.Single(repo.Restrictions);
    }

    [Fact]
    public async Task TransitionOfOutdatedVersionIsRefused()
    {
        // Arrange
        var repo = new FakeOperationalRestrictionRepository();
        var service = CreateService(repo);
        var originator = Guid.NewGuid();
        var draft = await CreateDraftAsync(service, originator);
        await service.SubmitForApprovalAsync(draft.Id, originator);

        // Act - the original draft version is no longer the latest
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.SubmitForApprovalAsync(draft.Id, originator));

        // Assert
        Assert.Contains("outdated", exception.Message);
        Assert.Equal(2, repo.Restrictions.Count);
    }
}
