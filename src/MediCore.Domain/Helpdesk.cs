namespace MediCore.Domain.Helpdesk;

public enum TicketPriority { Low, Normal, High, Critical }
public enum TicketStatus { Open, Assigned, InProgress, Resolved, Closed, Reopened }

public sealed class SupportTicket
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid RequesterId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public Guid? AssignedToId { get; private set; }
    public string Category { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";
    public TicketPriority Priority { get; private set; }
    public TicketStatus Status { get; private set; } = TicketStatus.Open;
    public string? Resolution { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    private SupportTicket() { }
    public SupportTicket(Guid requesterId, Guid? departmentId, string category, string title, string description, TicketPriority priority)
    {
        if (requesterId == Guid.Empty || string.IsNullOrWhiteSpace(category) || category.Length > 100 || string.IsNullOrWhiteSpace(title) || title.Length > 200 || string.IsNullOrWhiteSpace(description) || description.Length > 4000 || !Enum.IsDefined(priority)) throw new ArgumentException("Valid helpdesk category, title, description and priority are required.");
        RequesterId = requesterId; DepartmentId = departmentId; Category = category.Trim(); Title = title.Trim(); Description = description.Trim(); Priority = priority;
    }
    public void Assign(Guid staffId)
    {
        if (staffId == Guid.Empty || Status is TicketStatus.Closed) throw new InvalidOperationException("Ticket cannot be assigned.");
        AssignedToId = staffId; Status = TicketStatus.Assigned; UpdatedAt = DateTimeOffset.UtcNow;
    }
    public void Start()
    {
        if (Status is not (TicketStatus.Assigned or TicketStatus.Reopened)) throw new InvalidOperationException("Ticket must be assigned or reopened before work starts.");
        Status = TicketStatus.InProgress; UpdatedAt = DateTimeOffset.UtcNow;
    }
    public void Resolve(string resolution)
    {
        if (Status != TicketStatus.InProgress || string.IsNullOrWhiteSpace(resolution) || resolution.Length > 4000) throw new InvalidOperationException("An in-progress ticket and resolution are required.");
        Resolution = resolution.Trim(); Status = TicketStatus.Resolved; ResolvedAt = UpdatedAt = DateTimeOffset.UtcNow;
    }
    public void Close()
    {
        if (Status != TicketStatus.Resolved) throw new InvalidOperationException("Only a resolved ticket can be closed.");
        Status = TicketStatus.Closed; UpdatedAt = DateTimeOffset.UtcNow;
    }
    public void Reopen()
    {
        if (Status is not (TicketStatus.Resolved or TicketStatus.Closed)) throw new InvalidOperationException("Only a resolved or closed ticket can be reopened.");
        Status = TicketStatus.Reopened; Resolution = null; ResolvedAt = null; UpdatedAt = DateTimeOffset.UtcNow;
    }
}

public sealed class TicketComment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TicketId { get; private set; }
    public Guid AuthorId { get; private set; }
    public string Text { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    private TicketComment() { }
    public TicketComment(Guid ticketId, Guid authorId, string text)
    {
        if (ticketId == Guid.Empty || authorId == Guid.Empty || string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw new ArgumentException("Valid comment is required.");
        TicketId = ticketId; AuthorId = authorId; Text = text.Trim();
    }
}
