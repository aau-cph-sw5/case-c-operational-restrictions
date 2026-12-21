using Backend.Authorization;
using Backend.Data;
using Backend.Exceptions;
using Backend.Lifecycle;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Models.Requests;

namespace Backend.Services;

public class OperationalRestrictionService
    : IOperationalRestrictionService
{
    private readonly RestrictionLifecycleService _lifecycleService;
    private readonly IOperationalRestrictionRepository _repository;
    private readonly IRestrictionTransitionEventRepository _transitionEventRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISignatureService _signatureService;
    private readonly INotificationService? _notificationService;
    private readonly ICancellationAwarenessRepository? _cancellationAwarenessRepository;
    private readonly IRestrictionEventBroadcaster? _eventBroadcaster;
    private readonly IUserRepository? _userRepository;

    public OperationalRestrictionService(
        RestrictionLifecycleService lifecycleService,
        IOperationalRestrictionRepository repository,
        IRestrictionTransitionEventRepository transitionEventRepository,
        IUnitOfWork unitOfWork,
        ISignatureService signatureService,
        INotificationService? notificationService = null,
        ICancellationAwarenessRepository? cancellationAwarenessRepository = null,
        IRestrictionEventBroadcaster? eventBroadcaster = null,
        IUserRepository? userRepository = null)
    {
        _lifecycleService = lifecycleService;
        _repository = repository;
        _transitionEventRepository = transitionEventRepository;
        _unitOfWork = unitOfWork;
        _signatureService = signatureService
            ?? throw new ArgumentNullException(nameof(signatureService));
        _notificationService = notificationService;
        _cancellationAwarenessRepository = cancellationAwarenessRepository;
        _eventBroadcaster = eventBroadcaster;
        _userRepository = userRepository;
    }

    /// <summary>
    /// Creates the first version of a new operational restriction as a draft.
    /// The creator is also recorded as the originator.
    /// </summary>
    public async Task<OperationalRestrictionDto> CreateRestrictionAsync(CreateRestrictionRequest data)
    {
        if (string.IsNullOrWhiteSpace(data.Title))
            throw new MissingRequiredRestrictionFieldException(nameof(data.Title));

        if (!data.StartDate.HasValue || data.StartDate.Value == default)
            throw new MissingRequiredRestrictionFieldException(nameof(data.StartDate));

        if (string.IsNullOrWhiteSpace(data.SituationDescription))
            throw new MissingRequiredRestrictionFieldException(nameof(data.SituationDescription));

        if (string.IsNullOrWhiteSpace(data.RestrictionDescription))
            throw new MissingRequiredRestrictionFieldException(nameof(data.RestrictionDescription));

        if (string.IsNullOrWhiteSpace(data.CancellationDescription))
            throw new MissingRequiredRestrictionFieldException(nameof(data.CancellationDescription));

        var startUtc = ToUtc(data.StartDate.Value);
        DateTime? endUtc = data.EndDate.HasValue ? ToUtc(data.EndDate.Value) : null;

        if (endUtc.HasValue && endUtc.Value <= startUtc)
            throw new InvalidRestrictionPeriodException(startUtc, endUtc.Value);

        var initialState = _lifecycleService.EnsureCanCreate(data);

        var now = DateTime.UtcNow;

        var restriction = new OperationalRestriction
        {
            RestrictionId = Guid.NewGuid(),
            OriginatorUserId = data.CreatedBy,
            CreatedBy = data.CreatedBy,
            Title = data.Title,
            Reference = data.Reference,
            SituationDescription = data.SituationDescription,
            RestrictionDescription = data.RestrictionDescription,
            CancellationDescription = data.CancellationDescription,
            State = initialState,
            StartDate = startUtc,
            EndDate = endUtc,
            CreatedAt = now,
            UpdatedAt = now,
            OriginalOperationalRestrictionId = null
        };

        await using var transaction = await _unitOfWork.BeginTransactionAsync();

        await _repository.AddAsync(restriction);

        await RecordTransitionAsync(
            restriction, RestrictionAction.CreateDraft, null, data.CreatedBy);

        await transaction.CommitAsync();

        _eventBroadcaster?.Publish(new RestrictionEventDto("created", restriction.RestrictionId, DateTime.UtcNow));

        return OperationalRestrictionDto.FromOperationalRestrictionToDto(restriction);
    }

    /// <summary>
    /// Retrieves an operational restriction by its ID. Throws an exception if not found.
    /// Drafts are private to their originator, so another user's draft is treated as not found.
    /// Resolves to the latest version of the restriction if newer versions exist.
    /// </summary>
    public async Task<OperationalRestrictionDto> GetByIdAsync(Guid id, Guid currentUserId)
    {
        var restriction = await GetLatestRestrictionOrThrowAsync(id);

        if (restriction.State == RestrictionState.Draft && restriction.OriginatorUserId != currentUserId)
            throw new OperationalRestrictionNotFoundException(id);

        return await CreateDtoWithHistoryAsync(restriction);
    }

    public async Task<OperationalRestrictionDto> GetByIdAsync(Guid id)
    {
        var restriction = await GetLatestRestrictionOrThrowAsync(id);

        return await CreateDtoWithHistoryAsync(restriction);
    }

    private async Task<OperationalRestrictionDto> CreateDtoWithHistoryAsync(
        OperationalRestriction restriction)
    {
        var dto = OperationalRestrictionDto.FromOperationalRestrictionToDto(restriction);
        var originatorSignature = _signatureService.GetOriginatorSignature(restriction.RestrictionId);
        if (originatorSignature != null && dto.OriginatorSignature == null)
            dto.OriginatorSignature = SignatureDto.FromDalEntity(originatorSignature);

        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        var events = await _transitionEventRepository.GetByOriginalRestrictionIdAsync(originalId);

        // Resolve actor ids to names so the UI can show "Aktør" as a name.
        var actorNames = new Dictionary<Guid, string>();
        if (_userRepository != null)
        {
            foreach (var actorId in events.Select(e => e.ActorId).Distinct())
            {
                var actor = await _userRepository.GetByIdAsync(actorId);
                if (actor != null)
                    actorNames[actorId] = actor.Name;
            }
        }

        dto.History = events.Select(transitionEvent => new RestrictionTransitionEventDto
        {
            Action = transitionEvent.Action.ToString(),
            FromState = transitionEvent.FromState?.ToString(),
            ToState = transitionEvent.ToState.ToString(),
            ActorId = transitionEvent.ActorId,
            ActorName = actorNames.GetValueOrDefault(transitionEvent.ActorId),
            OccurredAt = transitionEvent.OccurredAt
        }).ToList();

        // Resolve signee ids to names so the UI can show who signed, not just an id.
        var signeeIds = dto.Signatures
            .Select(signature => signature.SigneeId)
            .Concat(dto.OriginatorSignature == null
                ? Enumerable.Empty<Guid>()
                : new[] { dto.OriginatorSignature.SigneeId })
            .Distinct();

        var signeeNames = new Dictionary<Guid, string>();
        if (_userRepository != null)
        {
            foreach (var signeeId in signeeIds)
            {
                var signee = await _userRepository.GetByIdAsync(signeeId);
                if (signee != null)
                    signeeNames[signeeId] = signee.Name;
            }
        }

        foreach (var signature in dto.Signatures)
            signature.SigneeName = signeeNames.GetValueOrDefault(signature.SigneeId) ?? string.Empty;

        if (dto.OriginatorSignature != null)
            dto.OriginatorSignature.SigneeName =
                signeeNames.GetValueOrDefault(dto.OriginatorSignature.SigneeId) ?? string.Empty;

        return dto;
    }

    private async Task<OperationalRestriction> GetLatestRestrictionOrThrowAsync(Guid id)
    {
        var restriction = await _repository.GetByIdAsync(id)
            ?? throw new OperationalRestrictionNotFoundException(id);

        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        var versions = await _repository.GetAllAsync(
            r => r.RestrictionId == originalId || r.OriginalOperationalRestrictionId == originalId);

        var latestVersion = versions.OrderByDescending(v => v.Version).FirstOrDefault();
        if (latestVersion != null && latestVersion.RestrictionId != restriction.RestrictionId)
        {
            restriction = await _repository.GetByIdAsync(latestVersion.RestrictionId) ?? latestVersion;
        }

        return restriction;
    }

    public async Task<Signature> SignOriginatorAndAdvanceToPendingApprovalAsync(
        Guid id,
        Guid signerId,
        SigningContext? signingContext = null,
        CancellationToken cancellationToken = default)
    {
        if (_signatureService == null)
            throw new InvalidOperationException("SignatureService is not configured.");

        var signatureService = _signatureService;

        // Exclusive until the transaction has committed or the signature has been discarded,
        // so the signature is either committed or gone, never in between.
        return await signatureService.RunExclusiveAsync(async () =>
        {
            // Before the state check: a retry of an attempt that already committed gets that
            // signature back, even though the restriction is no longer a draft.
            var committed = await FindCommittedSignatureAsync(
                signingContext, signerId, RoleNames.Originator, id, cancellationToken);
            if (committed != null)
                return committed;

            var restriction = await _repository.GetByIdAsync(id)
                ?? throw new OperationalRestrictionNotFoundException(id);

            if (restriction.State != RestrictionState.Draft)
                throw new OperationalRestrictionNotSignableException(id, restriction.State.ToString());

            Signature? signature = null;
            try
            {
                signature = signatureService.SignOriginator(id, signerId, signingContext);

                await TransitionAsync(
                    id,
                    RestrictionAction.PendingDutyOperationsManagerApproval,
                    signerId,
                    newVersion =>
                    {
                        newVersion.SignatureSheet.Add(signature);
                    });

                return signature;
            }
            catch
            {
                if (signature != null)
                    signatureService.DiscardUnpersistedSignature(signature);

                throw;
            }
        }, cancellationToken);
    }

    // Must run inside the signing gate. Returns the signature an earlier attempt with this key
    // committed, or null if that attempt left none. A key that was used for another signing action
    // or another restriction is refused, so a retry can never be answered with a signature that
    // belongs somewhere else.
    private async Task<Signature?> FindCommittedSignatureAsync(
        SigningContext? signingContext,
        Guid signerId,
        string expectedRole,
        Guid restrictionId,
        CancellationToken cancellationToken)
    {
        if (_signatureService == null || signingContext?.AttemptKey is not { } attemptKey)
            return null;

        var existing = await _signatureService.FindSignatureAsync(attemptKey, signerId, cancellationToken);
        if (existing == null)
            return null;

        if (existing.SigneeRole != expectedRole
            || !await IsSameRestrictionAsync(existing.OperationalRestrictionId, restrictionId))
        {
            throw new AttemptKeyReusedException(attemptKey);
        }

        return existing;
    }

    // Two version ids belong to the same restriction when they share the original restriction.
    private async Task<bool> IsSameRestrictionAsync(Guid versionId, Guid otherVersionId)
    {
        if (versionId == otherVersionId)
            return true;

        var version = await _repository.GetByIdAsync(versionId);
        var otherVersion = await _repository.GetByIdAsync(otherVersionId);
        if (version == null || otherVersion == null)
            return false;

        return (version.OriginalOperationalRestrictionId ?? version.RestrictionId)
            == (otherVersion.OriginalOperationalRestrictionId ?? otherVersion.RestrictionId);
    }


    /// <summary>
    /// The control room supervisor signs the restriction for implementation, which moves it from PendingControlRoomSupervisorApproval to Active.
    /// Only users with the ControlroomSupervisor role may sign.
    /// </summary>
    public async Task<Signature> SignControlRoomSupervisorApprovalAsync(
        Guid id,
        Guid signerId,
        SigningContext? signingContext = null,
        CancellationToken cancellationToken = default)
    {
        var signatureService = _signatureService;

        return await signatureService.RunExclusiveAsync(async () =>
        {
            var committed = await FindCommittedSignatureAsync(
                signingContext, signerId, RoleNames.ControlroomSupervisor, id, cancellationToken);
            if (committed != null)
                return committed;

            var restriction = await _repository.GetByIdAsync(id)
                ?? throw new OperationalRestrictionNotFoundException(id);

            if (restriction.State != RestrictionState.PendingControlRoomSupervisorApproval)
                throw new OperationalRestrictionNotSignableException(id, restriction.State.ToString());

            Signature? signature = null;
            try
            {
                signature = signatureService.SignControlRoomSupervisor(id, signerId, signingContext);
                await TransitionAsync(
                    id,
                    RestrictionAction.Active,
                    signerId,
                    newVersion =>
                    {
                        newVersion.SignatureSheet.Add(signature);

                        newVersion.AssignedOperatorsIds =
                            signatureService.GetAtWorkAndOffWorkUserIds();
                    });

                return signature;
            }
            catch
            {
                if (signature != null)
                    signatureService.DiscardUnpersistedSignature(signature);

                throw;
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Retrieves all operational restrictions from the database. Returns an empty list if none are found.
    /// Drafts are only included for their originator.
    /// </summary>
    public async Task<List<OperationalRestrictionDto>> GetAllAsync(Guid currentUserId)
    {
        var restrictions = await _repository.GetAllAsync();

        // Every transition stores a new version, so only the latest version of each chain is listed.
        return restrictions
            .GroupBy(x => x.OriginalOperationalRestrictionId ?? x.RestrictionId)
            .Select(chain => chain.MaxBy(version => version.Version)!)
            .Where(x => x.State != RestrictionState.Draft || x.OriginatorUserId == currentUserId)
            .Select(OperationalRestrictionDto.FromOperationalRestrictionToDto)
            .ToList();
    }

    public Task<OperationalRestrictionDto> SubmitForApprovalAsync(
        Guid id,
        Guid actorId)
    {
        return TransitionAsync(
            id, RestrictionAction.PendingDutyOperationsManagerApproval, actorId);
    }

    // Versioned audit trail per MET-C-021: edits insert a new version row
    // instead of updating in place. Only the originator may edit, and only
    // while the restriction is still editable (Draft or ReturnedForChanges).
    public async Task<OperationalRestrictionDto> EditRestrictionAsync(
        Guid id,
        UpdateRestrictionRequest data,
        Guid actorId)
    {
        // Resolve the latest version so an edit never forks the history.
        var original = await GetLatestRestrictionOrThrowAsync(id);

        if (original.State is not (RestrictionState.Draft or RestrictionState.ReturnedForChanges))
            throw new OperationalRestrictionNotSignableException(id, original.State.ToString());

        if (original.OriginatorUserId != actorId)
            throw new NotOriginatorException(id, actorId);

        if (string.IsNullOrWhiteSpace(data.Title))
            throw new MissingRequiredRestrictionFieldException(nameof(data.Title));

        if (!data.StartDate.HasValue || data.StartDate.Value == default)
            throw new MissingRequiredRestrictionFieldException(nameof(data.StartDate));

        if (string.IsNullOrWhiteSpace(data.SituationDescription))
            throw new MissingRequiredRestrictionFieldException(nameof(data.SituationDescription));

        if (string.IsNullOrWhiteSpace(data.RestrictionDescription))
            throw new MissingRequiredRestrictionFieldException(nameof(data.RestrictionDescription));

        if (string.IsNullOrWhiteSpace(data.CancellationDescription))
            throw new MissingRequiredRestrictionFieldException(nameof(data.CancellationDescription));

        var startUtc = ToUtc(data.StartDate.Value);
        DateTime? endUtc = data.EndDate.HasValue ? ToUtc(data.EndDate.Value) : null;

        if (endUtc.HasValue && endUtc.Value <= startUtc)
            throw new InvalidRestrictionPeriodException(startUtc, endUtc.Value);

        // The state is preserved: editing a ReturnedForChanges restriction
        // keeps it ReturnedForChanges (with the reviewer's comment), so the
        // originator can sign it straight back into the approval queue.
        var newVersion = await SaveAsNewVersionAsync(original, v =>
        {
            v.Title = data.Title;
            v.Reference = data.Reference;
            v.SituationDescription = data.SituationDescription;
            v.RestrictionDescription = data.RestrictionDescription;
            v.CancellationDescription = data.CancellationDescription;
            v.StartDate = startUtc;
            v.EndDate = endUtc;
            v.CreatedBy = actorId;
        }, copySignatures: false);

        _eventBroadcaster?.Publish(new RestrictionEventDto("updated", newVersion.RestrictionId, DateTime.UtcNow));

        return await CreateDtoWithHistoryAsync(newVersion);
    }

    public async Task<OperationalRestrictionDto> ApproveRestrictionAsync(
        Guid id,
        Guid approverId)
    {
        var restriction = await GetRestrictionOrThrowAsync(id);

        // Separation of duties: even with an approving role, the originator
        // of a restriction must not approve it themselves.
        if (restriction.OriginatorUserId == approverId)
            throw new SelfApprovalNotAllowedException(id, approverId);

        var signature = _signatureService.SignDutyOperationsManager(id, approverId);
        OperationalRestrictionDto approved;
        try
        {
            approved = await TransitionAsync(
                id,
                RestrictionAction.Approved,
                approverId,
                version => version.SignatureSheet.Add(signature));
        }
        catch
        {
            _signatureService.DiscardUnpersistedSignature(signature);
            throw;
        }

        return await TransitionAsync(
            approved.Id,
            RestrictionAction.PendingControlRoomSupervisorApproval,
            approverId);
    }

    public Task<OperationalRestrictionDto> SubmitForControlRoomSupervisorApprovalAsync(
        Guid id,
        Guid actorId)
    {
        return TransitionAsync(
            id, RestrictionAction.PendingControlRoomSupervisorApproval, actorId);
    }

    public Task<OperationalRestrictionDto> ActivateRestrictionAsync(
        Guid id,
        Guid approverId)
    {
        return TransitionAsync(id, RestrictionAction.Active, approverId);
    }

    public Task<OperationalRestrictionDto> DenyRestrictionAsync(
        Guid id,
        Guid approverId,
        string reason)
    {
        return TransitionAsync(
            id,
            RestrictionAction.CancelledRefused,
            approverId,
            v =>
            {
                v.ReviewerId = approverId;
                v.ReviewDescription = reason;
            });
    }

    public Task<OperationalRestrictionDto> ReturnForChangesAsync(
        Guid id,
        Guid reviewerId,
        string reason)
    {
        return TransitionAsync(
            id,
            RestrictionAction.ReturnedForChanges,
            reviewerId,
            v =>
            {
                v.ReviewerId = reviewerId;
                v.ReviewDescription = reason;
            });
    }

    public Task<OperationalRestrictionDto> ResubmitRestrictionAsync(
        Guid id,
        Guid actorId)
    {
        return TransitionAsync(id, RestrictionAction.Resubmit, actorId);
    }

    // Cancellation chain (C5.1-C5.3), three signatures on one linear chain:
    // the originator starts it, the Duty Operations Manager confirms the cause
    // is resolved, and the Control Room Supervisor takes it out of force.
    // Each step is refused unless the previous one is complete: the lifecycle
    // only allows each action from its declared From state.

    /// <summary>
    /// Step 1: the originator signs an Active restriction cancelled once its
    /// cause is resolved, moving it to PendingCancellation.
    /// </summary>
    public Task<OperationalRestrictionDto> StartCancellationAsync(Guid id, Guid actorId)
    {
        return SignCancellationAndTransitionAsync(
            id,
            RestrictionAction.OriginatorStartCancellation,
            actorId,
            null,
            restriction =>
            {
                if (restriction.OriginatorUserId != actorId)
                    throw new NotOriginatorException(id, actorId);
            });
    }

    /// <summary>
    /// Step 2: the Duty Operations Manager confirms the cause is resolved and
    /// signs, moving the restriction to CancellationApproved.
    /// </summary>
    public Task<OperationalRestrictionDto> ApproveCancellationAsync(Guid id, Guid approverId)
    {
        return SignCancellationAndTransitionAsync(
            id,
            RestrictionAction.DutyOperationsManagerApproveCancellation,
            approverId,
            RoleNames.DutyOperationsManager,
            restriction =>
            {
                // Separation of duties, as for approval: the originator must
                // not confirm their own cancellation.
                if (restriction.OriginatorUserId == approverId)
                    throw new SelfApprovalNotAllowedException(id, approverId);
            });
    }

    /// <summary>
    /// Step 3: the Control Room Supervisor signs to take the restriction out
    /// of force.
    /// </summary>
    public Task<OperationalRestrictionDto> ControlRoomCancellationAsync(Guid id, Guid actorId)
    {
        return ControlRoomCancellationAfterAwarenessAsync(id, actorId);
    }

    private async Task<OperationalRestrictionDto> ControlRoomCancellationAfterAwarenessAsync(
        Guid id,
        Guid actorId)
    {
        var restriction = await _repository.GetByIdAsync(id)
            ?? throw new OperationalRestrictionNotFoundException(id);
        if (restriction.State != RestrictionState.CancellationApproved)
            throw new OperationalRestrictionNotSignableException(id, restriction.State.ToString());
        if (!_signatureService.HasRole(actorId, RoleNames.ControlroomSupervisor))
            throw new NotControlRoomSupervisorException(actorId);

        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        var signerIds = await GetImplementationSignerIdsAsync(originalId);
        if (signerIds.Count == 0)
            throw new InvalidOperationException(
                "The signers of this restriction's implementation could not be determined.");

        var awarenessRepository = GetCancellationAwarenessRepository();
        var accountedSignerIds = (await awarenessRepository.GetByOriginalRestrictionIdAsync(originalId))
            .Select(record => record.ImplementationSignerId)
            .ToHashSet();
        var outstandingSignerIds = signerIds.Where(signerId => !accountedSignerIds.Contains(signerId)).ToList();
        if (outstandingSignerIds.Count > 0)
            throw new CancellationAwarenessIncompleteException(id, outstandingSignerIds);

        return await SignCancellationAndTransitionAsync(
            id, RestrictionAction.ControlRoomCancellation, actorId, RoleNames.ControlroomSupervisor);
    }

    public async Task<List<CancellationAwarenessStatusDto>> GetCancellationAwarenessAsync(Guid id, Guid currentUserId)
    {
        var restriction = await GetLatestRestrictionOrThrowAsync(id);
        if (restriction.State == RestrictionState.Draft && restriction.OriginatorUserId != currentUserId)
            throw new OperationalRestrictionNotFoundException(id);

        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        var signerIds = await GetImplementationSignerIdsAsync(originalId);
        if (signerIds.Count == 0)
        {
            if (restriction.State is RestrictionState.PendingCancellation or RestrictionState.CancellationApproved)
            {
                throw new InvalidOperationException(
                    "The signers of this restriction's implementation could not be determined.");
            }

            return new List<CancellationAwarenessStatusDto>();
        }

        var awarenessRepository = GetCancellationAwarenessRepository();
        var records = (await awarenessRepository.GetByOriginalRestrictionIdAsync(originalId))
            .ToDictionary(record => record.ImplementationSignerId);

        var statuses = new List<CancellationAwarenessStatusDto>();
        foreach (var signerId in signerIds)
        {
            records.TryGetValue(signerId, out var record);

            // Cancellations completed before awareness tracking have no records.
            var status = record?.Outcome.ToString()
                ?? (restriction.State == RestrictionState.OutOfForce ? "NotTracked" : "Pending");

            statuses.Add(new CancellationAwarenessStatusDto
            {
                SignerId = signerId,
                SignerName = record?.ImplementationSignerName
                    ?? await awarenessRepository.GetUserNameAsync(signerId)
                    ?? signerId.ToString(),
                Status = status,
                Reason = record?.Reason,
                RecordedByUserId = record?.ActorId,
                RecordedByName = record?.ActorName,
                RecordedAt = record?.OccurredAt
            });
        }

        return statuses;
    }

    public Task<List<CancellationAwarenessStatusDto>> ConfirmCancellationAwarenessAsync(
        Guid id,
        Guid signerId)
    {
        return RecordCancellationAwarenessAsync(
            id,
            signerId,
            signerId,
            CancellationAwarenessOutcome.Confirmed,
            null);
    }

    public async Task<List<CancellationAwarenessStatusDto>> RecordCancellationAwarenessUnobtainableAsync(
        Guid id,
        Guid signerId,
        string reason,
        Guid managerId)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is required to mark confirmation as unobtainable.", nameof(reason));

        if (!_signatureService.HasRole(managerId, RoleNames.DutyOperationsManager))
            throw new NotDutyOperationsManagerException(managerId);

        return await RecordCancellationAwarenessAsync(
            id,
            signerId,
            managerId,
            CancellationAwarenessOutcome.Unobtainable,
            reason.Trim());
    }

    private async Task<List<CancellationAwarenessStatusDto>> RecordCancellationAwarenessAsync(
        Guid id,
        Guid signerId,
        Guid actorId,
        CancellationAwarenessOutcome outcome,
        string? reason)
    {
        var restriction = await GetLatestRestrictionOrThrowAsync(id);
        EnsureCancellationAwarenessCanBeRecorded(restriction);

        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        if (!(await GetImplementationSignerIdsAsync(originalId)).Contains(signerId))
            throw new NotImplementationSignerException(signerId);

        var awarenessRepository = GetCancellationAwarenessRepository();
        if (await awarenessRepository.GetAsync(originalId, signerId) != null)
            throw new CancellationAwarenessAlreadyRecordedException(signerId);

        var signerName = await awarenessRepository.GetUserNameAsync(signerId) ?? signerId.ToString();
        var actorName = await awarenessRepository.GetUserNameAsync(actorId) ?? actorId.ToString();

        await awarenessRepository.AddAsync(new CancellationAwarenessRecord
        {
            Id = Guid.NewGuid(),
            OriginalRestrictionId = originalId,
            ImplementationSignerId = signerId,
            ImplementationSignerName = signerName,
            Outcome = outcome,
            Reason = reason,
            ActorId = actorId,
            ActorName = actorName,
            OccurredAt = DateTime.UtcNow
        });

        return await GetCancellationAwarenessAsync(id, actorId);
    }

    private static void EnsureCancellationAwarenessCanBeRecorded(OperationalRestriction restriction)
    {
        if (restriction.State is not (RestrictionState.PendingCancellation or RestrictionState.CancellationApproved))
            throw new OperationalRestrictionNotSignableException(
                restriction.RestrictionId,
                restriction.State.ToString());
    }

    // Implementation signers are everyone on the signature sheet of the latest
    // Active version; cancellation signatures land on later versions.
    private async Task<List<Guid>> GetImplementationSignerIdsAsync(Guid originalRestrictionId)
    {
        var activeVersions = await _repository.GetAllAsync(
            r => (r.RestrictionId == originalRestrictionId
                    || r.OriginalOperationalRestrictionId == originalRestrictionId)
                && r.State == RestrictionState.Active);
        var activeVersion = activeVersions.MaxBy(version => version.Version);
        if (activeVersion == null)
            return new List<Guid>();

        // GetAllAsync does not load signatures, so reload the version by id.
        var withSignatures = await _repository.GetByIdAsync(activeVersion.RestrictionId);

        return withSignatures?.SignatureSheet
            .OrderBy(signature => signature.SignedAt)
            .Select(signature => signature.SigneeId)
            .Distinct()
            .ToList()
            ?? new List<Guid>();
    }

    private ICancellationAwarenessRepository GetCancellationAwarenessRepository()
    {
        return _cancellationAwarenessRepository
            ?? throw new InvalidOperationException("Cancellation awareness persistence is not configured.");
    }

    // Shared by the three cancellation steps. The From state of the action is
    // checked before signing, so an out-of-sequence step creates no signature.
    private async Task<OperationalRestrictionDto> SignCancellationAndTransitionAsync(
        Guid id,
        RestrictionAction action,
        Guid actorId,
        string? requiredRole,
        Action<OperationalRestriction>? ensureActorAllowed = null)
    {
        var restriction = await _repository.GetByIdAsync(id)
            ?? throw new OperationalRestrictionNotFoundException(id);

        ensureActorAllowed?.Invoke(restriction);

        if (RestrictionLifecycle.Transitions[action].From != restriction.State)
            throw new OperationalRestrictionNotSignableException(id, restriction.State.ToString());

        var signature = _signatureService.SignCancellation(id, actorId, requiredRole);
        try
        {
            return await TransitionAsync(
                id,
                action,
                actorId,
                version => version.SignatureSheet.Add(signature));
        }
        catch
        {
            _signatureService.DiscardUnpersistedSignature(signature);
            throw;
        }
    }

    public async Task<OperationalRestrictionDto> GetRestrictionByIdAsync(Guid id)
    {
        var restriction = await _repository.GetByIdAsync(id)
            ?? throw new OperationalRestrictionNotFoundException(id);

        return OperationalRestrictionDto.FromOperationalRestrictionToDto(restriction);
    }

    public async Task<List<OperationalRestrictionDto>> GetAllAsync()
    {
        var restrictions = await _repository.GetAllAsync();
        return restrictions
            .Select(OperationalRestrictionDto.FromOperationalRestrictionToDto)
            .ToList();
    }

    public async Task<List<OperationalRestrictionDto>> GetActiveRestrictionsAsync()
    {
        var restrictions = await _repository.GetAllAsync(
            r => r.State == RestrictionState.Active);

        return restrictions
            .Select(OperationalRestrictionDto.FromOperationalRestrictionToDto)
            .ToList();
    }

    private async Task<OperationalRestriction> GetRestrictionOrThrowAsync(
        Guid id)
    {
        return await _repository.GetByIdAsync(id)
            ?? throw new InvalidOperationException(
                $"Restriction with ID '{id}' was not found.");
    }

    // Single entry point for lifecycle transitions (MET-C-002): the target state
    // comes from RestrictionLifecycle, guards are evaluated against the version
    // the transition would produce (stored data plus the changes it applies),
    // every transition is recorded as an audit event, and the holders of the
    // role the new step waits on are notified (MET-C-019).
    private async Task<OperationalRestrictionDto> TransitionAsync(
        Guid id,
        RestrictionAction action,
        Guid actorId,
        Action<OperationalRestriction>? applyChanges = null)
    {
        var restriction = await GetRestrictionOrThrowAsync(id);

        await EnsureIsLatestVersionAsync(restriction);

        var nextState = _lifecycleService.GetNextState(restriction.State, action);

        var newVersion = CreateNextVersion(restriction, v =>
        {
            v.State = nextState;
            v.CreatedBy = actorId;
            applyChanges?.Invoke(v);
        });

        _lifecycleService.EnsureCanTransition(
            restriction.State,
            action,
            OperationalRestrictionDto.FromOperationalRestrictionToDto(newVersion));

        await using var transaction = await _unitOfWork.BeginTransactionAsync();

        await _repository.AddAsync(newVersion);

        await RecordTransitionAsync(newVersion, action, restriction.State, actorId);

        // MET-C-019: notify the role the new step waits on, inside the same transaction.
        if (_notificationService != null)
            await _notificationService.NotifyRestrictionTransitionAsync(newVersion, actorId);

        await transaction.CommitAsync();

        _eventBroadcaster?.Publish(new RestrictionEventDto("updated", newVersion.RestrictionId, DateTime.UtcNow));

        return await CreateDtoWithHistoryAsync(newVersion);
    }

    // Transitioning an older version would fork the history, so only the
    // newest version of a restriction may move.
    private async Task EnsureIsLatestVersionAsync(OperationalRestriction restriction)
    {
        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;

        var versions = await _repository.GetAllAsync(
            r => r.RestrictionId == originalId
                || r.OriginalOperationalRestrictionId == originalId);

        if (versions.Any(v => v.Version > restriction.Version))
        {
            throw new InvalidOperationException(
                $"Restriction version '{restriction.RestrictionId}' is outdated. " +
                "Only the latest version can be transitioned.");
        }
    }

    private Task RecordTransitionAsync(
        OperationalRestriction version,
        RestrictionAction action,
        RestrictionState? fromState,
        Guid actorId)
    {
        return _transitionEventRepository.AddAsync(new RestrictionTransitionEvent
        {
            Id = Guid.NewGuid(),
            RestrictionVersionId = version.RestrictionId,
            OriginalRestrictionId = version.OriginalOperationalRestrictionId ?? version.RestrictionId,
            Action = action,
            FromState = fromState,
            ToState = version.State,
            ActorId = actorId,
            OccurredAt = DateTime.UtcNow
        });
    }

    // Versioned audit trail per MET-C-021: writes insert a new version row
    // instead of updating in place.
    private async Task<OperationalRestriction> SaveAsNewVersionAsync(
        OperationalRestriction original,
        Action<OperationalRestriction> applyChanges,
        bool copySignatures)
    {
        var newVersion = CreateNextVersion(original, applyChanges, copySignatures);

        await _repository.AddAsync(newVersion);

        return newVersion;
    }

    private static OperationalRestriction CreateNextVersion(
        OperationalRestriction original,
        Action<OperationalRestriction> applyChanges,
        bool copySignatures = true)
    {
        var now = DateTime.UtcNow;
        var newRestrictionId = Guid.NewGuid();

        // Signatures and files are one-to-many child rows, so each version gets
        // its own copies; reusing the original instances would re-insert them
        // with their existing keys. Content edits start a fresh approval cycle.
        var newVersion = new OperationalRestriction
        {
            RestrictionId = newRestrictionId,
            OriginatorUserId = original.OriginatorUserId,
            CreatedBy = original.CreatedBy,
            Title = original.Title,
            Reference = original.Reference,
            SituationDescription = original.SituationDescription,
            RestrictionDescription = original.RestrictionDescription,
            CancellationDescription = original.CancellationDescription,
            SignatureSheet = copySignatures
                ? original.SignatureSheet
                    .Select(s => new Signature
                    {
                        Id = Guid.NewGuid(),
                        RequiresSignatureId = s.RequiresSignatureId,
                        OperationalRestrictionId = newRestrictionId,
                        RestrictionVersion = s.RestrictionVersion,
                        SigneeId = s.SigneeId,
                        SigneeRole = s.SigneeRole,
                        SignedAt = s.SignedAt
                    })
                    .ToList()
                : new List<Signature>(),
            State = original.State,
            StartDate = original.StartDate,
            EndDate = original.EndDate,
            CreatedAt = now,
            ArchivedAt = original.ArchivedAt,
            RetentionUntil = original.RetentionUntil,
            Files = original.Files
                .Select(f => new Backend.Models.Entities.File
                {
                    FileId = Guid.NewGuid(),
                    FileName = f.FileName,
                    StoragePath = f.StoragePath,
                    RestrictionId = newRestrictionId,
                    CreatedAt = f.CreatedAt
                })
                .ToList(),
            Version = original.Version + 1,
            ReviewerId = original.ReviewerId,
            ApprovedForSigning = original.ApprovedForSigning,
            ReviewDescription = original.ReviewDescription,
            AssignedOperatorsIds = new List<Guid>(original.AssignedOperatorsIds),
            UpdatedAt = now,
            OriginalOperationalRestrictionId =
                original.OriginalOperationalRestrictionId ?? original.RestrictionId
        };

        applyChanges(newVersion);

        return newVersion;
    }

    private static DateTime ToUtc(DateTime dateTime) =>
        dateTime.Kind switch
        {
            DateTimeKind.Utc => dateTime,
            DateTimeKind.Local => dateTime.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dateTime, DateTimeKind.Utc)
        };
}
