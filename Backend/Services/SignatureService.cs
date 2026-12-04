using Backend.Authorization;
using Backend.Data;
using Backend.Exceptions;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Models.Requests;

using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public class SignatureService(
    AppDbContext appDbContext
)
{
    private readonly AppDbContext _appDbContext = appDbContext;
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

    //Midlertidigt mens der ikke er database
    public Guid GetSomeRandomRequiredSignatureId()
    {
        if (_requiredSignatures.Count == 0)
            CreateRequiredSignatures(Guid.NewGuid());

        return _requiredSignatures[Random.Shared.Next(_requiredSignatures.Count)].Id;
    }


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

                return replayed;
            }

            if (requiredSignature.RequiresSignatureStatus != RequiresSignatureStatus.PendingSignature)
                throw new RequiresSignatureNotSignableException(requiresSignatureId, requiredSignature.RequiresSignatureStatus.ToString());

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

    internal void DiscardUnpersistedSignature(Signature signature)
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
        //I fremtiden skal den hente alle RequiredSignatures fra OperationalId i db, som skal invalideres
        foreach (var requiredSignature in _requiredSignatures.Where(required => required.OperationalRestrictionId == operationalRestrictionId))
        {
            requiredSignature.RequiresSignatureStatus = RequiresSignatureStatus.Invalid;
        }
    }


    public bool IsSignatureValid(Guid signatureId)
    {
        var signature = _signatures.FirstOrDefault(x => x.Id == signatureId);

        if (signature == null)
            throw new SignatureNotFoundException(signatureId);

        return GetRequiresSignatureById(signature.RequiresSignatureId).RequiresSignatureStatus == RequiresSignatureStatus.CompletedSignature;
    }
}
