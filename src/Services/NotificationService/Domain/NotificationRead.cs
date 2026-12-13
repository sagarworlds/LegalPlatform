using System;

namespace NotificationService.Domain;

public class NotificationRead
{
    public Guid Id { get; set; }
    public Guid NotificationId { get; set; }
    public Guid UserId { get; set; }
    public DateTime ReadAt { get; set; } = DateTime.UtcNow;

    public NotificationRead(Guid id, Guid notificationId, Guid userId)
    {
        Id = id;
        NotificationId = notificationId;
        UserId = userId;
        ReadAt = DateTime.UtcNow;
    }

    public NotificationRead() { }
}
