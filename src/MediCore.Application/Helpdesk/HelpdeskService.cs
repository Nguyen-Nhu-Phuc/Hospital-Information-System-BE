using MediCore.Contracts;
using MediCore.Domain.Helpdesk;

namespace MediCore.Application.Helpdesk;

public interface IHelpdeskStore
{
    Task<SupportTicket?> TicketAsync(Guid id, CancellationToken ct);
    Task<bool> IsItStaffAsync(Guid actorId, CancellationToken ct);
    Task<bool> IsActiveUserAsync(Guid actorId, CancellationToken ct);
    Task<Guid?> DepartmentAsync(Guid actorId, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class HelpdeskService(IHelpdeskStore store)
{
    public async Task<Guid> CreateAsync(SupportTicketCreateRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await store.IsActiveUserAsync(actorId, ct)) throw new ForbiddenException("Active account required.");
        var ticket = new SupportTicket(actorId, await store.DepartmentAsync(actorId, ct), request.Category, request.Title, request.Description, request.Priority);
        store.Add(ticket); await store.SaveAsync(ct); return ticket.Id;
    }
    public async Task AssignAsync(Guid id, Guid staffId, Guid actorId, CancellationToken ct)
    {
        if (!await store.IsItStaffAsync(actorId, ct) || !await store.IsItStaffAsync(staffId, ct)) throw new ForbiddenException("Active IT staff required.");
        var ticket = await store.TicketAsync(id, ct) ?? throw new NotFoundException("Ticket not found.");
        ticket.Assign(staffId); await store.SaveAsync(ct);
    }
    public async Task StartAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        var ticket = await store.TicketAsync(id, ct) ?? throw new NotFoundException("Ticket not found.");
        if (ticket.AssignedToId != actorId) throw new ForbiddenException("Assigned IT staff required.");
        ticket.Start(); await store.SaveAsync(ct);
    }
    public async Task ResolveAsync(Guid id, string resolution, Guid actorId, CancellationToken ct)
    {
        var ticket = await store.TicketAsync(id, ct) ?? throw new NotFoundException("Ticket not found.");
        if (ticket.AssignedToId != actorId) throw new ForbiddenException("Assigned IT staff required.");
        ticket.Resolve(resolution); await store.SaveAsync(ct);
    }
    public async Task CloseAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        var ticket = await store.TicketAsync(id, ct) ?? throw new NotFoundException("Ticket not found.");
        if (ticket.RequesterId != actorId && !await store.IsItStaffAsync(actorId, ct)) throw new ForbiddenException("Requester or IT staff required.");
        ticket.Close(); await store.SaveAsync(ct);
    }
    public async Task ReopenAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        var ticket = await store.TicketAsync(id, ct) ?? throw new NotFoundException("Ticket not found.");
        if (ticket.RequesterId != actorId) throw new ForbiddenException("Requester required.");
        ticket.Reopen(); await store.SaveAsync(ct);
    }
    public async Task<Guid> CommentAsync(Guid id, string text, Guid actorId, CancellationToken ct)
    {
        var ticket = await store.TicketAsync(id, ct) ?? throw new NotFoundException("Ticket not found.");
        if (ticket.RequesterId != actorId && !await store.IsItStaffAsync(actorId, ct)) throw new ForbiddenException("Ticket participant required.");
        var comment = new TicketComment(id, actorId, text);
        store.Add(comment); await store.SaveAsync(ct); return comment.Id;
    }
}
