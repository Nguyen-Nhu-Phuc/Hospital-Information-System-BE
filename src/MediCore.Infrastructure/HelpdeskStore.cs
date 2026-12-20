using MediCore.Application.Helpdesk;
using MediCore.Domain.Helpdesk;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Infrastructure;

public sealed class HelpdeskStore(MediCoreDbContext db) : IHelpdeskStore
{
    public Task<SupportTicket?> TicketAsync(Guid id, CancellationToken ct) => db.SupportTickets.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> IsItStaffAsync(Guid actorId, CancellationToken ct) => db.Users.AnyAsync(x => x.Id == actorId && x.IsActive && db.UserRoles.Any(ur => ur.UserId == actorId && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "ITSupport")), ct);
    public Task<bool> IsActiveUserAsync(Guid actorId, CancellationToken ct) => db.Users.AnyAsync(x => x.Id == actorId && x.IsActive, ct);
    public Task<Guid?> DepartmentAsync(Guid actorId, CancellationToken ct) => db.Users.Where(x => x.Id == actorId).Select(x => x.DepartmentId).SingleOrDefaultAsync(ct);
    public void Add<T>(T entity) where T : class => db.Add(entity);
    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
