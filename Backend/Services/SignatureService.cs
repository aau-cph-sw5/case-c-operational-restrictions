using Backend.Authorization;
using Backend.Data;
using Backend.Exceptions;
using Backend.Models.DTOs;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Models.Requests;

using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public class SignatureService(
    AppDbContext appDbContext,
    IRestrictionEventBroadcaster? eventBroadcaster = null
) : ISignatureService
{
    private readonly AppDbContext _appDbContext = appDbContext;
    private readonly IRestrictionEventBroadcaster? _eventBroadcaster = eventBroadcaster;
    //Midlertidigt mens der ikke er database
    private static readonly List<RequiresSignature> _requiredSignatures = [];
    //Midlertidigt mens der ikke er database
    private static readonly List<Signature> _signatures = [];
    // Guards check-and-add on the in-memory lists, so a double tap cannot create two signatures.
    private static readonly Lock s_syncRoot = new();
    // Held from the first write to the commit of a signing action, so a status lookup or a retry
    // can only see a signature that is committed or has been discarded, never one in between.
    private static readonly SemaphoreSlim s_signingGate = new(1, 1);

    /// <summary>
    /// Runs a signing action while holding the signing gate. The token only cancels the wait for
    /// the gate: once the action has started it is not interrupted, so it commits or is undone.
    /// </summary>
    public async Task<T> RunExclusiveAsync<T>(
        Func<Task<T>> signingAction, CancellationToken cancellationToken = default)
    {
        await s_signingGate.WaitAsync(cancellationToken);
        try
        {
            return await signingAction();
        }
        finally
        {
            s_signingGate.Release();
        }
    }

    /// <summary>
    /// Returns the committed signature of an attempt, or null if that attempt left none. Waits for
    /// any signing action in flight first. Use it from outside a signing action, such as the
    /// status endpoint.
    /// </summary>
    public async Task<Signature?> FindCommittedSignatureAsync(
        Guid attemptKey, Guid signerUserId, CancellationToken cancellationToken = default)
    {
        await s_signingGate.WaitAsync(cancellationToken);
        try
        {
            return await FindSignatureAsync(attemptKey, signerUserId, cancellationToken);
        }
        finally
        {
            s_signingGate.Release();
        }
    }

    /// <summary>
    /// Looks up the signature of an attempt without taking the signing gate, so it must be called
    /// from inside <see cref="RunExclusiveAsync{T}"/>. The in-memory list is checked first, then
    /// the database, so the answer survives a restart for signatures stored with their restriction.
    /// </summary>
    public async Task<Signature?> FindSignatureAsync(
        Guid attemptKey, Guid signerUserId, CancellationToken cancellationToken = default)
    {
        var inMemory = FindInMemory(attemptKey, signerUserId);
        if (inMemory != null)
            return inMemory;

        return await _appDbContext.Set<Signature>()
            .AsNoTracking()
            .Where(signature => signature.AttemptKey == attemptKey && signature.SigneeId == signerUserId)
            .OrderBy(signature => signature.SignedAt)
            .ThenBy(signature => signature.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static Signature? FindInMemory(Guid attemptKey, Guid signerUserId)
    {
        lock (s_syncRoot)
        {
            return _signatures.FirstOrDefault(
                signature => signature.AttemptKey == attemptKey && signature.SigneeId == signerUserId);
        }
    }

    private Task<List<RequiresSignature>> LoadUserRequirementsAsync(Guid userId)
    {
        return _appDbContext.RequiresSignatures
            .Include(required => required.OperationalRestriction)
            .Where(required => required.SigneeId == userId)
            .ToListAsync();
    }

    private (bool Changed, List<RequiresSignature> NewlyAdded) SyncUserRequirements(
        Guid userId,
        DateTime now,
        List<OperationalRestriction> latestRestrictions,
        HashSet<Guid> latestIds,
        HashSet<Guid> latestOriginalIds,
        List<RequiresSignature> userRequirements)
    {
        var changed = false;
        foreach (var oldPending in userRequirements.Where(required =>
                     required.RequiresSignatureStatus == RequiresSignatureStatus.PendingSignature
                     && required.OperationalRestriction != null
                     && latestOriginalIds.Contains(
                         required.OperationalRestriction.OriginalOperationalRestrictionId
                         ?? required.OperationalRestrictionId)
                     && !latestIds.Contains(required.OperationalRestrictionId)))
        {
            oldPending.RequiresSignatureStatus = RequiresSignatureStatus.Invalid;
            changed = true;
        }

        var newlyAdded = new List<RequiresSignature>();
        foreach (var restriction in latestRestrictions)
        {
            var existing = userRequirements.FirstOrDefault(required =>
                required.OperationalRestrictionId == restriction.RestrictionId);
            if (existing != null)
                continue;

            var requiredSignature = new RequiresSignature
            {
                Id = Guid.NewGuid(),
                OperationalRestrictionId = restriction.RestrictionId,
                SigneeId = userId,
                CreatedAt = now,
                RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
            };
            _appDbContext.RequiresSignatures.Add(requiredSignature);
            userRequirements.Add(requiredSignature);
            newlyAdded.Add(requiredSignature);
            changed = true;
        }

        return (changed, newlyAdded);
    }

    private Task<bool> IsOperatorAsync(Guid userId)
    {
        return _appDbContext.UserRoleAssignments
            .AnyAsync(assignment =>
                assignment.UserId == userId &&
                assignment.Role.Name == RoleNames.Operator);
    }

    public async Task<List<RequiredSignatureDto>> GetPendingRequiredSignaturesAsync(Guid userId)
    {
        if (!await IsOperatorAsync(userId))
            return [];

        var now = DateTime.UtcNow;
        var allRestrictions = await _appDbContext.OperationalRestrictions
            .AsNoTracking()
            .ToListAsync();

        var latestRestrictions = allRestrictions
            .GroupBy(restriction =>
                restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId)
            .Select(group => group
                .OrderByDescending(restriction => restriction.Version)
                .ThenByDescending(restriction => restriction.CreatedAt)
                .First())
            .Where(restriction => restriction.State == RestrictionState.Active
                                  && restriction.StartDate <= now
                                  && (restriction.EndDate == null || restriction.EndDate >= now))
            .ToList();
        var latestIds = latestRestrictions.Select(restriction => restriction.RestrictionId).ToHashSet();
        var latestOriginalIds = latestRestrictions
            .Select(restriction =>
                restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId)
            .ToHashSet();

        var userRequirements = await LoadUserRequirementsAsync(userId);
        var (changed, newlyAdded) = SyncUserRequirements(
            userId, now, latestRestrictions, latestIds, latestOriginalIds, userRequirements);

        if (changed)
        {
            try
            {
                await _appDbContext.SaveChangesAsync();
            }
            catch (DbUpdateException) when (newlyAdded.Count > 0)
            {
                // A concurrent request for the same operator inserted one or more
                // RequiresSignature rows first. Detach conflicting newly added entries,
                // requery persisted rows, and save only any remaining changes.
                foreach (var entry in newlyAdded)
                    _appDbContext.Entry(entry).State = EntityState.Detached;

                userRequirements = await LoadUserRequirementsAsync(userId);
                var (retryChanged, _) = SyncUserRequirements(
                    userId, now, latestRestrictions, latestIds, latestOriginalIds, userRequirements);

                if (retryChanged)
                    await _appDbContext.SaveChangesAsync();
            }
        }

        var currentRestrictionsById = latestRestrictions.ToDictionary(
            restriction => restriction.RestrictionId);
        return userRequirements
            .Where(required => latestIds.Contains(required.OperationalRestrictionId)
                               && required.RequiresSignatureStatus == RequiresSignatureStatus.PendingSignature)
            .Select(required =>
            {
                var restriction = currentRestrictionsById[required.OperationalRestrictionId];
                return new RequiredSignatureDto
                {
                    RequiresSignatureId = required.Id,
                    RestrictionId = restriction.RestrictionId,
                    RestrictionVersion = restriction.Version,
                    Title = restriction.Title,
                    Reference = restriction.Reference,
                    StartDate = restriction.StartDate,
                    EndDate = restriction.EndDate
                };
            })
            .OrderBy(required => required.StartDate)
            .ToList();
    }

    public async Task<OperationalRestrictionDto> GetRequiredRestrictionForReviewAsync(
        Guid requiresSignatureId, Guid userId)
    {
        if (!await IsOperatorAsync(userId))
            throw new NotOperatorException(userId);

        var requiredSignature = await _appDbContext.RequiresSignatures
            .Include(required => required.OperationalRestriction)
            .SingleOrDefaultAsync(required => required.Id == requiresSignatureId);
        if (requiredSignature == null)
            throw new RequiresSignatureNotFoundException(requiresSignatureId);
        if (requiredSignature.SigneeId != userId)
            throw new NotRequiredSignerException(userId, requiresSignatureId);
        if (requiredSignature.RequiresSignatureStatus != RequiresSignatureStatus.PendingSignature
            || requiredSignature.OperationalRestriction is not { State: RestrictionState.Active })
            throw new RequiresSignatureNotSignableException(
                requiresSignatureId, requiredSignature.RequiresSignatureStatus.ToString());
        var restriction = requiredSignature.OperationalRestriction;
        var now = DateTime.UtcNow;
        if (restriction.StartDate > now || (restriction.EndDate is { } endDate && endDate < now))
            throw new RequiresSignatureNotSignableException(requiresSignatureId, "Restriction is not in force");
        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        var latestRestrictionId = await _appDbContext.OperationalRestrictions
            .Where(candidate => (candidate.OriginalOperationalRestrictionId ?? candidate.RestrictionId) == originalId)
            .OrderByDescending(candidate => candidate.Version)
            .ThenByDescending(candidate => candidate.CreatedAt)
            .Select(candidate => candidate.RestrictionId)
            .FirstAsync();
        if (latestRestrictionId != restriction.RestrictionId)
            throw new RequiresSignatureNotSignableException(requiresSignatureId, "A newer restriction version is in force");

        requiredSignature.OpenedAt = now;
        await _appDbContext.SaveChangesAsync();
        return OperationalRestrictionDto.FromOperationalRestrictionToDto(restriction);
    }

    public async Task<Signature> SignRequiredSignatureAsync(Guid requiresSignatureId, Guid signerUserId)
    {
        if (!await IsOperatorAsync(signerUserId))
            throw new NotOperatorException(signerUserId);

        var requiredSignature = await _appDbContext.RequiresSignatures
            .Include(required => required.OperationalRestriction)
            .SingleOrDefaultAsync(required => required.Id == requiresSignatureId);
        if (requiredSignature == null)
            throw new RequiresSignatureNotFoundException(requiresSignatureId);

        if (requiredSignature.SigneeId != signerUserId)
            throw new NotRequiredSignerException(signerUserId, requiresSignatureId);
        if (requiredSignature.RequiresSignatureStatus != RequiresSignatureStatus.PendingSignature)
            throw new RequiresSignatureNotSignableException(
                requiresSignatureId, requiredSignature.RequiresSignatureStatus.ToString());
        if (requiredSignature.OpenedAt == null)
            throw new RequiresSignatureNotSignableException(requiresSignatureId, "Restriction must be opened before signing");
        if (requiredSignature.OperationalRestriction is not { State: RestrictionState.Active } restriction)
            throw new RequiresSignatureNotSignableException(requiresSignatureId, "Restriction is not in force");

        var now = DateTime.UtcNow;
        if (restriction.StartDate > now || (restriction.EndDate is { } endDate && endDate < now))
            throw new RequiresSignatureNotSignableException(requiresSignatureId, "Restriction is not in force");

        var originalId = restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId;
        var latest = await _appDbContext.OperationalRestrictions
            .Where(candidate => (candidate.OriginalOperationalRestrictionId ?? candidate.RestrictionId) == originalId)
            .OrderByDescending(candidate => candidate.Version)
            .ThenByDescending(candidate => candidate.CreatedAt)
            .FirstAsync();
        if (latest.RestrictionId != restriction.RestrictionId)
            throw new RequiresSignatureNotSignableException(requiresSignatureId, "A newer restriction version is in force");

        var signature = new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = requiredSignature.Id,
            OperationalRestrictionId = restriction.RestrictionId,
            RestrictionVersion = restriction.Version,
            SigneeId = signerUserId,
            SigneeRole = string.Join(", ", GetRoleNames(signerUserId)),
            SignedAt = now
        };
        requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.CompletedSignature;
        _appDbContext.Signatures.Add(signature);

        var obsoletePending = await _appDbContext.RequiresSignatures
            .Include(required => required.OperationalRestriction)
            .Where(required => required.SigneeId == signerUserId
                               && required.Id != requiredSignature.Id
                               && required.RequiresSignatureStatus == RequiresSignatureStatus.PendingSignature
                               && required.OperationalRestriction != null
                               && (required.OperationalRestriction.OriginalOperationalRestrictionId
                                   ?? required.OperationalRestrictionId) == originalId)
            .ToListAsync();
        foreach (var old in obsoletePending)
            old.RequiresSignatureStatus = RequiresSignatureStatus.Invalid;

        await _appDbContext.SaveChangesAsync();

        _eventBroadcaster?.Publish(new RestrictionEventDto(
            "signed",
            restriction.RestrictionId,
            now));

        return signature;
    }

    private int GetRestrictionVersion(Guid operationalRestrictionId)
    {
        return _appDbContext.OperationalRestrictions
            .Where(restriction => restriction.RestrictionId == operationalRestrictionId)
            .Select(restriction => restriction.Version)
            .Single();
    }

    public async Task<RequiredSignatureOverrideEventDto> RecordRequiredSignatureOverrideAsync(
        Guid actorId, string reason)
    {
        if (!await IsOperatorAsync(actorId))
            throw new NotOperatorException(actorId);

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("An override reason is required.", nameof(reason));

        var pending = await GetPendingRequiredSignaturesAsync(actorId);
        if (pending.Count == 0)
            throw new InvalidOperationException("There are no pending required signatures to override.");

        var auditEvent = new RequiredSignatureOverrideEvent
        {
            Id = Guid.NewGuid(),
            ActorId = actorId,
            ActorRole = string.Join(", ", GetRoleNames(actorId)),
            OccurredAt = DateTime.UtcNow,
            Reason = reason.Trim(),
            PendingCount = pending.Count,
            PendingRestrictionIds = System.Text.Json.JsonSerializer.Serialize(
                pending.Select(required => required.RestrictionId).Distinct())
        };
        _appDbContext.RequiredSignatureOverrideEvents.Add(auditEvent);
        await _appDbContext.SaveChangesAsync();

        return ToOverrideDto(auditEvent);
    }

    public async Task<List<RequiredSignatureOverrideEventDto>> GetRequiredSignatureOverridesAsync()
    {
        var events = await _appDbContext.RequiredSignatureOverrideEvents
            .AsNoTracking()
            .OrderByDescending(auditEvent => auditEvent.OccurredAt)
            .ToListAsync();
        return events.Select(ToOverrideDto).ToList();
    }

    private static RequiredSignatureOverrideEventDto ToOverrideDto(RequiredSignatureOverrideEvent auditEvent) =>
        new()
        {
            Id = auditEvent.Id,
            ActorId = auditEvent.ActorId,
            ActorRole = auditEvent.ActorRole,
            OccurredAt = auditEvent.OccurredAt,
            Reason = auditEvent.Reason,
            PendingCount = auditEvent.PendingCount,
            PendingRestrictionIds = System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(
                auditEvent.PendingRestrictionIds) ?? []
        };

    // The users who must read and sign a restriction when it becomes active:
    // everyone at work or off work at that moment (i.e. not on holiday).
    public List<Guid> GetAtWorkAndOffWorkUserIds()
    {
        return _appDbContext.Users
            .Where(user => user.WorkingStatus == UserWorkingStatus.AtWork
                        || user.WorkingStatus == UserWorkingStatus.OffWork)
            .Select(user => user.Id)
            .ToList();
    }

    public List<RequiresSignature> CreateRequiredSignatures(Guid operationalRestrictionId)
    {
        var createdSignatures = _appDbContext.Users
            .Where(user => user.WorkingStatus != UserWorkingStatus.OnHoliday)
            .Select(user => new RequiresSignature
            {
                Id = Guid.NewGuid(),
                OperationalRestrictionId = operationalRestrictionId,
                SigneeId = user.Id,
                RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
            })
            .ToList();

        //her skal de tilføjes til db i fremtiden
        _requiredSignatures.AddRange(createdSignatures);

        return createdSignatures;
    }


    public RequiresSignature GetRequiresSignatureById(Guid requiresSignatureId)
    {
        //her skal de hentes fra db i fremtiden
        var requiredSignature = _requiredSignatures.FirstOrDefault(required => required.Id == requiresSignatureId);

        if (requiredSignature == null)
            throw new RequiresSignatureNotFoundException(requiresSignatureId);

        return requiredSignature;
    }

    public List<RequiresSignature> GetRequiresSignaturesByOperationalRestrictionId(Guid operationalRestrictionId)
    {
        //her skal de hentes fra db i fremtiden
        return _requiredSignatures
            .Where(required => required.OperationalRestrictionId == operationalRestrictionId)
            .ToList();
    }


    /// <summary>
    /// Creates an immutable signature for the given required signature.
    /// The signer must be the user the signature is required from, and the required
    /// signature must still be unsigned and not invalidated by a newer restriction version.
    /// </summary>
    public Signature Sign(Guid requiresSignatureId, Guid signerUserId, SigningContext? signingContext = null)
    {
        var context = signingContext ?? SigningContext.Unknown;
        var requiredSignature = GetRequiresSignatureById(requiresSignatureId);

        if (requiredSignature.SigneeId != signerUserId)
            throw new NotRequiredSignerException(signerUserId, requiresSignatureId);

        // Role names are read before taking the lock.
        var roleNames = string.Join(", ", GetRoleNames(signerUserId));

        lock (s_syncRoot)
        {
            // A retry of an attempt that already committed gets the same signature back.
            if (context.AttemptKey is { } attemptKey
                && FindInMemory(attemptKey, signerUserId) is { } replayed)
            {
                // The key belongs to this signing action only if it signed this required signature.
                if (replayed.RequiresSignatureId != requiredSignature.Id)
                    throw new AttemptKeyReusedException(attemptKey);
            Id = Guid.NewGuid(),
            RequiresSignatureId = requiredSignature.Id,
            OperationalRestrictionId = requiredSignature.OperationalRestrictionId,
            SigneeId = signerUserId,
            RestrictionVersion = GetRestrictionVersion(requiredSignature.OperationalRestrictionId),
            SigneeRole = string.Join(", ", GetRoleNames(signerUserId)),
            SignedAt = DateTime.UtcNow
        };
        //Dette skal smides i databasen selvfølgelig uden de virtuelle fields
        _signatures.Add(signature);

                return replayed;
            }

            if (requiredSignature.RequiresSignatureStatus != RequiresSignatureStatus.PendingSignature)
                throw new RequiresSignatureNotSignableException(requiresSignatureId, requiredSignature.RequiresSignatureStatus.ToString());
        _eventBroadcaster?.Publish(new RestrictionEventDto(
            "signed",
            requiredSignature.OperationalRestrictionId,
            DateTime.UtcNow));

            var signature = new Signature
            {
                Id = Guid.NewGuid(),
                RequiresSignatureId = requiredSignature.Id,
                OperationalRestrictionId = requiredSignature.OperationalRestrictionId,
                SigneeId = signerUserId,
                SigneeRole = roleNames,
                SignedAt = DateTime.UtcNow,
                DeviceClass = context.DeviceClass,
                UserAgent = context.UserAgent,
                AttemptKey = context.AttemptKey
            };
            //Dette skal smides i databasen selvfølgelig uden de virtuelle fields
            _signatures.Add(signature);

            //dette skal opdateres i databasen
            requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.CompletedSignature;

            return signature;
        }
    }

    public Signature SignOriginator(Guid operationalRestrictionId, Guid signerUserId, SigningContext? signingContext = null)
    {
        var context = signingContext ?? SigningContext.Unknown;

        lock (s_syncRoot)
        {
            return SignOriginatorLocked(operationalRestrictionId, signerUserId, context);
        }
    }

    private static Signature SignOriginatorLocked(Guid operationalRestrictionId, Guid signerUserId, SigningContext context)
    {
        var existingSignature = _signatures.FirstOrDefault(signature =>
            signature.OperationalRestrictionId == operationalRestrictionId
            && signature.SigneeId == signerUserId
            && signature.SigneeRole == RoleNames.Originator);

        if (existingSignature != null)
        {
            throw new RequiresSignatureNotSignableException(
                existingSignature.RequiresSignatureId,
                RequiresSignatureStatus.CompletedSignature.ToString());
        }

        var requiredSignature = new RequiresSignature
        {
            Id = Guid.NewGuid(),
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
        };
        _requiredSignatures.Add(requiredSignature);

        var signature = new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = requiredSignature.Id,
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RestrictionVersion = GetRestrictionVersion(operationalRestrictionId),
            SigneeRole = RoleNames.Originator,
            SignedAt = DateTime.UtcNow,
            DeviceClass = context.DeviceClass,
            UserAgent = context.UserAgent,
            AttemptKey = context.AttemptKey
        };
        _signatures.Add(signature);
        requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.CompletedSignature;

        return signature;
    }

    public Signature SignDutyOperationsManager(Guid operationalRestrictionId, Guid signerUserId)
    {
        if (!GetRoleNames(signerUserId).Contains(RoleNames.DutyOperationsManager))
            throw new NotDutyOperationsManagerException(signerUserId);

        if (_signatures.Any(signature =>
                signature.OperationalRestrictionId == operationalRestrictionId
                && signature.SigneeRole.Split(", ")
                    .Contains(RoleNames.DutyOperationsManager)))
        {
            throw new InvalidOperationException(
                "A duty operations manager has already signed this restriction.");
        }

        var requiredSignature = new RequiresSignature
        {
            Id = Guid.NewGuid(),
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
        };
        _requiredSignatures.Add(requiredSignature);

        var signature = new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = requiredSignature.Id,
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RestrictionVersion = GetRestrictionVersion(operationalRestrictionId),
            SigneeRole = string.Join(", ", GetRoleNames(signerUserId)),
            SignedAt = DateTime.UtcNow
        };
        _signatures.Add(signature);
        requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.CompletedSignature;

        return signature;
    }

    public Signature? GetOriginatorSignature(Guid operationalRestrictionId)
    {
        return _signatures.FirstOrDefault(signature =>
            signature.OperationalRestrictionId == operationalRestrictionId
            && signature.SigneeRole == RoleNames.Originator);
    }

    /// <summary>
    /// Creates the control room supervisor's signature for implementation.
    /// Only a user with the ControlroomSupervisor role may sign, and each restriction.
    /// Can only be signed once.
    /// </summary>

    public Signature SignControlRoomSupervisor(Guid operationalRestrictionId, Guid signerUserId, SigningContext? signingContext = null)
    {
        var context = signingContext ?? SigningContext.Unknown;
        var signer = _appDbContext.Users.SingleOrDefault(user => user.Id == signerUserId);

        if (signer == null || !GetRoleNames(signerUserId).Contains(RoleNames.ControlroomSupervisor))
            throw new NotControlRoomSupervisorException(signerUserId);

        lock (s_syncRoot)
        {
            return SignControlRoomSupervisorLocked(operationalRestrictionId, signerUserId, context);
        }
    }

    private static Signature SignControlRoomSupervisorLocked(Guid operationalRestrictionId, Guid signerUserId, SigningContext context)
    {
        var existingSignature = _signatures.FirstOrDefault(
            signature => signature.OperationalRestrictionId == operationalRestrictionId
                         && signature.SigneeRole == RoleNames.ControlroomSupervisor);

        if (existingSignature != null)
            throw new InvalidOperationException("Signature already exists.");

        var requiredSignature = new RequiresSignature
        {
            Id = Guid.NewGuid(),
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
        };
        _requiredSignatures.Add(requiredSignature);

        var signature = new Signature
        {
            Id = Guid.NewGuid(),
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RestrictionVersion = GetRestrictionVersion(operationalRestrictionId),
            SigneeRole = RoleNames.ControlroomSupervisor,
            RequiresSignatureId = requiredSignature.Id,
            SignedAt = DateTime.UtcNow,
            DeviceClass = context.DeviceClass,
            UserAgent = context.UserAgent,
            AttemptKey = context.AttemptKey
        };
        _signatures.Add(signature);

        requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.CompletedSignature;

        return signature;
    }

    public Signature? GetControlRoomSupervisorSignature(Guid operationalRestrictionId)
    {
        return _signatures.FirstOrDefault(signature =>
            signature.OperationalRestrictionId == operationalRestrictionId
            && signature.SigneeRole == RoleNames.ControlroomSupervisor
        );
    }

    // Cancellation ("closure") signatures for the C5.1-C5.3 chain. Unlike the
    // implementation signatures above, the same role signs again when the
    // restriction is cancelled, so no duplicate-signature check is applied
    // here; the lifecycle state machine refuses a repeated step instead.
    // A null requiredRole is the originator step, which records the signer's roles.
    public Signature SignCancellation(Guid operationalRestrictionId, Guid signerUserId, string? requiredRole)
    {
        var roleNames = GetRoleNames(signerUserId);

        if (requiredRole == RoleNames.DutyOperationsManager && !roleNames.Contains(RoleNames.DutyOperationsManager))
            throw new NotDutyOperationsManagerException(signerUserId);

        if (requiredRole == RoleNames.ControlroomSupervisor && !roleNames.Contains(RoleNames.ControlroomSupervisor))
            throw new NotControlRoomSupervisorException(signerUserId);

        var requiredSignature = new RequiresSignature
        {
            Id = Guid.NewGuid(),
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            RequiresSignatureStatus = RequiresSignatureStatus.PendingSignature
        };
        _requiredSignatures.Add(requiredSignature);

        var signature = new Signature
        {
            Id = Guid.NewGuid(),
            RequiresSignatureId = requiredSignature.Id,
            OperationalRestrictionId = operationalRestrictionId,
            SigneeId = signerUserId,
            SigneeRole = requiredRole ?? string.Join(", ", roleNames),
            RestrictionVersion = GetRestrictionVersion(operationalRestrictionId),
            SignedAt = DateTime.UtcNow
        };
        _signatures.Add(signature);
        requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.CompletedSignature;

        return signature;
    }


    // The signer's current role names, resolved from the database so the
    // recorded label matches the data-driven role assignments.
    private List<string> GetRoleNames(Guid userId)
    {
        return _appDbContext.UserRoleAssignments
            .Where(assignment => assignment.UserId == userId)
            .Join(_appDbContext.Roles,
                assignment => assignment.RoleId,
                role => role.Id,
                (assignment, role) => role.Name)
            .OrderBy(name => name)
            .ToList();
    }

    public bool HasRole(Guid userId, string roleName)
    {
        return GetRoleNames(userId).Contains(roleName);
    }

    public void DiscardUnpersistedSignature(Signature signature)
    {
        var requiredSignature = GetRequiresSignatureById(signature.RequiresSignatureId);

        if (!_signatures.Remove(signature) || !_requiredSignatures.Remove(requiredSignature))
        {
            throw new InvalidOperationException(
                $"Could not discard unpersisted signature {signature.Id}.");
        }
    }



    public void InvalidateRequiredSignatures(Guid operationalRestrictionId)
    {
        foreach (var requiredSignature in _requiredSignatures.Where(required => required.OperationalRestrictionId == operationalRestrictionId))
        {
            requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.Invalid;
        }

        var persistedRequirements = _appDbContext.RequiresSignatures
            .Where(required => required.OperationalRestrictionId == operationalRestrictionId)
            .ToList();
        foreach (var requiredSignature in persistedRequirements)
            requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.Invalid;

        if (persistedRequirements.Count > 0)
            _appDbContext.SaveChanges();
    }


    public bool IsSignatureValid(Guid signatureId)
    {
        var signature = _signatures.FirstOrDefault(x => x.Id == signatureId);
        if (signature == null)
        {
            signature = _appDbContext.Signatures
                .AsNoTracking()
                .FirstOrDefault(candidate => candidate.Id == signatureId);
        }

        if (signature == null)
            throw new SignatureNotFoundException(signatureId);

        var requiredSignature = _requiredSignatures
            .FirstOrDefault(required => required.Id == signature.RequiresSignatureId)
            ?? _appDbContext.RequiresSignatures
                .AsNoTracking()
                .FirstOrDefault(required => required.Id == signature.RequiresSignatureId)
            ?? throw new RequiresSignatureNotFoundException(signature.RequiresSignatureId);

        return requiredSignature.RequiresSignatureStatus == RequiresSignatureStatus.CompletedSignature;
    }


    public List<RequiresSignature> GetRequiredSignaturesByRestrictionId(
        Guid operationalRestrictionId)
    {
        var inMemoryRequirements = _requiredSignatures
            .Where(required =>
                required.OperationalRestrictionId == operationalRestrictionId)
            .ToList();
        var persistedRequirements = _appDbContext.RequiresSignatures
            .Where(required => required.OperationalRestrictionId == operationalRestrictionId)
            .ToList();

        return inMemoryRequirements
            .Concat(persistedRequirements)
            .GroupBy(required => required.Id)
            .Select(group => group.First())
            .ToList();
    }


    public List<SignatureStatusDto> GetSignatureStatuses(Guid operationalRestrictionId)
    {
        // Required signatures are keyed to the restriction version that was in
        // force when they were created, so match every version in the chain,
        // not just the id that was passed in.
        var originalId = _appDbContext.OperationalRestrictions
            .AsNoTracking()
            .Where(restriction => restriction.RestrictionId == operationalRestrictionId)
            .Select(restriction => (Guid?)(restriction.OriginalOperationalRestrictionId ?? restriction.RestrictionId))
            .FirstOrDefault();

        var chainIds = originalId is null || originalId == Guid.Empty
            ? new List<Guid> { operationalRestrictionId }
            : _appDbContext.OperationalRestrictions
                .AsNoTracking()
                .Where(restriction => restriction.RestrictionId == originalId
                    || restriction.OriginalOperationalRestrictionId == originalId)
                .Select(restriction => restriction.RestrictionId)
                .ToList();

        var requiredSignatures = _requiredSignatures
            .Where(required => chainIds.Contains(required.OperationalRestrictionId))
            .Concat(_appDbContext.RequiresSignatures
                .AsNoTracking()
                .Where(required => chainIds.Contains(required.OperationalRestrictionId)))
            .GroupBy(required => required.Id)
            .Select(group => group.First())
            .ToList();

        var signeeIds = requiredSignatures
            .Select(required => required.SigneeId)
            .Distinct()
            .ToList();

        var users = _appDbContext.Users
            .Where(user => signeeIds.Contains(user.Id))
            .ToDictionary(user => user.Id);

        return requiredSignatures.Select(required =>
        {
            users.TryGetValue(required.SigneeId, out var user);

            return new SignatureStatusDto
            {
                RequiresSignatureId = required.Id,
                SigneeId = required.SigneeId,
                SigneeName = user?.Name ?? "Unknown",
                SigneeRole = string.Join(", ", GetRoleNames(required.SigneeId)),
                Status = required.RequiresSignatureStatus.ToString()
            };
        }).ToList();
    }

}
