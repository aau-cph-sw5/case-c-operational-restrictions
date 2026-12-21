using Backend.Models.Entities;
using Backend.Models.Requests;

namespace Backend.Services;

public interface ISignatureService
{
    Task<T> RunExclusiveAsync<T>(Func<Task<T>> signingAction, CancellationToken cancellationToken = default);
    Task<Signature?> FindSignatureAsync(Guid attemptKey, Guid signerUserId, CancellationToken cancellationToken = default);
    Signature SignOriginator(Guid operationalRestrictionId, Guid signerUserId, SigningContext? signingContext = null);
    Signature? GetOriginatorSignature(Guid operationalRestrictionId);
    Signature SignDutyOperationsManager(Guid operationalRestrictionId, Guid signerUserId);
    Signature SignControlRoomSupervisor(Guid operationalRestrictionId, Guid signerUserId, SigningContext? signingContext = null);
    Signature SignCancellation(Guid operationalRestrictionId, Guid signerUserId, string? requiredRole);
    bool HasRole(Guid userId, string roleName);
    List<Guid> GetAtWorkAndOffWorkUserIds();
    void DiscardUnpersistedSignature(Signature signature);
}
