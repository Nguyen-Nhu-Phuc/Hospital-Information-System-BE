namespace MediCore.Domain.Notifications;

public sealed class UserNotification
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid UserId { get; private set; }
    public string Kind { get; private set; } = "";
    public string ResourceType { get; private set; } = "";
    public Guid ResourceId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; private set; }
    public DateTimeOffset? DispatchedAt { get; private set; }
    private UserNotification() { }
    public UserNotification(Guid userId, string kind, string resourceType, Guid resourceId)
    {
        if (userId == Guid.Empty || resourceId == Guid.Empty || string.IsNullOrWhiteSpace(kind) || kind.Length > 60 || string.IsNullOrWhiteSpace(resourceType) || resourceType.Length > 100) throw new ArgumentException("Valid notification recipient and resource are required.");
        UserId = userId; Kind = kind.Trim(); ResourceType = resourceType.Trim(); ResourceId = resourceId;
    }
    public void MarkRead()
    {
        ReadAt ??= DateTimeOffset.UtcNow;
    }
    public void MarkDispatched()
    {
        DispatchedAt ??= DateTimeOffset.UtcNow;
    }
}
