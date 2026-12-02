using Backend.Models.Entities;
using Backend.Models.Requests;

namespace Backend.Services;

public interface INotificationService
{
    Guid AddNotification(CreateNotificationRequest request);

    Task ResolveActionRequiredAsync(Guid operationalRestrictionId, Guid recipientUserId);

    Task NotifyRestrictionTransitionAsync(OperationalRestriction newVersion, Guid actorId);

    Task<List<Notification>> GetNotificationsForUserAsync(Guid recipientUserId);

    Task<bool> MarkAsReadAsync(Guid notificationId, Guid recipientUserId);

    Task UpdateAllNotificationsAsync();

    Task ResolveCompletedCancellationNotificationsAsync(
    CancellationToken cancellationToken = default)
    => Task.CompletedTask;

}

