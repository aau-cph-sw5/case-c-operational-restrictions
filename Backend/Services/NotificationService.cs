
using Backend.Authorization;
using Backend.Data;
using Backend.Exceptions;
using Backend.Models.Entities;
using Backend.Models.Enums;
using Backend.Models.Requests;

using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

// Outbox (ADR 0008): these methods only add changes to the shared AppDbContext.
// The calling service saves them in the same SaveChanges as the restriction's state change.
public class NotificationService(
    AppDbContext appDbContext,
    SignatureService signatureService
) : INotificationService
{
    private readonly AppDbContext _appDbContext = appDbContext;
    private readonly SignatureService _signatureService = signatureService;

    public Guid AddNotification(CreateNotificationRequest request)
    {
        if (request.Type == NotificationType.SystemInfo)
        {
            if (string.IsNullOrWhiteSpace(request.Title))
                throw new InvalidNotificationException(
                    "A SystemInfo notification must have a title.");

            if (request.OperationalRestrictionId != null)
                throw new InvalidNotificationException(
                    "A SystemInfo notification cannot be about a restriction.");
        }
        else if (request.OperationalRestrictionId == null)
        {
            throw new InvalidNotificationException(
                $"A {request.Type} notification must be about a restriction.");
        }

        var now = DateTime.UtcNow;

        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            RecipientUserId = request.RecipientUserId,
            OperationalRestrictionId = request.OperationalRestrictionId,
            Type = request.Type,
            Title = request.Title,
            Message = request.Message,
            RequiresAction = request.RequiresAction,
            CreatedAt = now,
            Deliveries =
            [
                new NotificationDelivery
                {
                    Id = Guid.NewGuid(),
                    Status = DeliveryStatus.Pending,
                    AttemptCount = 0,
                    NextAttemptAt = now
                }
            ]
        };

        _appDbContext.Add(notification);
        AddAuditEntry(notification, NotificationAuditEventType.Created, now);

        return notification.Id;
    }

    public async Task ResolveActionRequiredAsync(
        Guid operationalRestrictionId,
        Guid recipientUserId)
    {
        var openNotifications = await _appDbContext.Notifications
            .Include(x => x.Deliveries)
            .Where(x =>
                x.OperationalRestrictionId == operationalRestrictionId &&
                x.RecipientUserId == recipientUserId &&
                x.RequiresAction &&
                x.ResolvedAt == null)
            .ToListAsync();

        var now = DateTime.UtcNow;

        foreach (var notification in openNotifications)
        {
            notification.ResolvedAt = now;
            Resolve(notification, now);
        }
    }

    public async Task NotifyRestrictionTransitionAsync(
        OperationalRestriction newVersion,
        Guid actorId)
    {
        var now = DateTime.UtcNow;

        await ResolveOpenForRestrictionAsync(newVersion, now);

        switch (newVersion.State)
        {
            case RestrictionState.PendingDutyOperationsManagerApproval:
                await NotifyRoleAsync(
                    RoleNames.DutyOperationsManager,
                    newVersion,
                    actorId,
                    $"Driftsrestriktionen \"{newVersion.Title}\" afventer din godkendelse og underskrift.");
                break;

            case RestrictionState.PendingControlRoomSupervisorApproval:
                await NotifyRoleAsync(
                    RoleNames.ControlroomSupervisor,
                    newVersion,
                    actorId,
                    $"Driftsrestriktionen \"{newVersion.Title}\" afventer din underskrift.");
                break;

            case RestrictionState.ReturnedForChanges:
                var reason = string.IsNullOrWhiteSpace(newVersion.ReviewDescription)
                    ? string.Empty
                    : $" Begrundelse: {newVersion.ReviewDescription}";

                AddNotification(new CreateNotificationRequest(
                    RecipientUserId: newVersion.OriginatorUserId,
                    Type: NotificationType.ChangesRequested,
                    RequiresAction: true,
                    OperationalRestrictionId: newVersion.RestrictionId,
                    Message: $"Driftsrestriktionen \"{newVersion.Title}\" er sendt retur med ønske om ændringer.{reason}"));
                break;

            case RestrictionState.Active:
                await NotifyOperatorsForSignatureAsync(newVersion);
                break;
        }

        await _appDbContext.SaveChangesAsync();
    }

    private async Task NotifyOperatorsForSignatureAsync(
        OperationalRestriction restriction)
    {
        var existingSignatures = _signatureService
            .GetRequiresSignaturesByOperationalRestrictionId(
                restriction.RestrictionId);

        var requiredSignatures = existingSignatures.Count > 0
            ? existingSignatures
            : _signatureService.CreateRequiredSignatures(
                restriction.RestrictionId);

        foreach (var requiredSignature in requiredSignatures)
        {
            AddNotification(new CreateNotificationRequest(
                RecipientUserId: requiredSignature.SigneeId,
                Type: NotificationType.SignatureRequired,
                RequiresAction: true,
                OperationalRestrictionId: restriction.RestrictionId,
                Message: $"Driftsrestriktionen \"{restriction.Title}\" er aktiv og afventer din underskrift."));
        }
    }

    private async Task ResolveOpenForRestrictionAsync(
        OperationalRestriction newVersion,
        DateTime now)
    {
        var originalId =
            newVersion.OriginalOperationalRestrictionId ?? newVersion.RestrictionId;

        var versionIds = await _appDbContext.OperationalRestrictions
            .Where(r =>
                r.RestrictionId == originalId ||
                r.OriginalOperationalRestrictionId == originalId)
            .Select(r => r.RestrictionId)
            .ToListAsync();

        var openNotifications = await _appDbContext.Notifications
            .Include(x => x.Deliveries)
            .Where(x =>
                x.OperationalRestrictionId != null &&
                versionIds.Contains(x.OperationalRestrictionId.Value) &&
                x.RequiresAction &&
                x.ResolvedAt == null)
            .ToListAsync();

        foreach (var notification in openNotifications)
        {
            Resolve(notification, now);
        }
    }

    private async Task NotifyRoleAsync(
        string roleName,
        OperationalRestriction restriction,
        Guid actorId,
        string message)
    {
        var recipientIds = await _appDbContext.UserRoleAssignments
            .Where(a => a.Role.Name == roleName && a.UserId != actorId)
            .Select(a => a.UserId)
            .Distinct()
            .ToListAsync();

        foreach (var recipientId in recipientIds)
        {
            AddNotification(new CreateNotificationRequest(
                RecipientUserId: recipientId,
                Type: NotificationType.SignatureRequired,
                RequiresAction: true,
                OperationalRestrictionId: restriction.RestrictionId,
                Message: message));
        }
    }

    private void Resolve(Notification notification, DateTime now)
    {
        notification.ResolvedAt = now;
        AddAuditEntry(notification, NotificationAuditEventType.Resolved, now);

        foreach (var delivery in notification.Deliveries
            .Where(d =>
                d.Status == DeliveryStatus.Pending ||
                d.Status == DeliveryStatus.Failed))
        {
            delivery.Status = DeliveryStatus.Cancelled;
            delivery.NextAttemptAt = null;
        }
    }

    public async Task<List<Notification>> GetNotificationsForUserAsync(
        Guid recipientUserId)
    {
        await UpdateAllNotificationsAsync();
        await _appDbContext.SaveChangesAsync();

        return await _appDbContext.Notifications
            .AsNoTracking()
            .Where(x => x.RecipientUserId == recipientUserId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();
    }

    public async Task<bool> MarkAsReadAsync(
        Guid notificationId,
        Guid recipientUserId)
    {
        var notification = await _appDbContext.Notifications
            .FirstOrDefaultAsync(x =>
                x.Id == notificationId &&
                x.RecipientUserId == recipientUserId);

        if (notification == null)
            return false;

        if (notification.ReadAt == null)
        {
            var now = DateTime.UtcNow;
            notification.ReadAt = now;

            AddAuditEntry(
                notification,
                NotificationAuditEventType.Read,
                now);

            await _appDbContext.SaveChangesAsync();
        }

        return true;
    }

    public async Task UpdateAllNotificationsAsync()
    {
        var openNotifications = await _appDbContext.Notifications
            .Include(x => x.Deliveries)
            .Where(x => x.RequiresAction && x.ResolvedAt == null)
            .ToListAsync();

        var now = DateTime.UtcNow;

        foreach (var notification in openNotifications)
        {
            if (notification.Type == NotificationType.SignatureRequired &&
                notification.OperationalRestrictionId != null)
            {
                var requiresSignatures = _signatureService
                    .GetRequiresSignaturesByOperationalRestrictionId(
                        notification.OperationalRestrictionId.Value);

                if (requiresSignatures.Any(rs =>
                    rs.SigneeId == notification.RecipientUserId &&
                    rs.RequiresSignatureStatus ==
                    RequiresSignatureStatus.CompletedSignature))
                {
                    Resolve(notification, now);
                }
            }
        }
    }

    // Adds an append-only audit entry (C-021).
    private void AddAuditEntry(
        Notification notification,
        NotificationAuditEventType eventType,
        DateTime occurredAt)
    {
        _appDbContext.Add(new NotificationAuditEntry
        {
            Id = Guid.NewGuid(),
            NotificationId = notification.Id,
            RecipientUserId = notification.RecipientUserId,
            OperationalRestrictionId = notification.OperationalRestrictionId,
            EventType = eventType,
            OccurredAt = occurredAt
        });
    }
}
