using MediCore.Domain.Helpdesk;

namespace MediCore.Contracts;

public sealed record SupportTicketCreateRequest(string Category, string Title, string Description, TicketPriority Priority);
public sealed record TicketAssignRequest(Guid StaffId);
public sealed record TicketResolveRequest(string Resolution);
public sealed record TicketCommentRequest(string Text);
