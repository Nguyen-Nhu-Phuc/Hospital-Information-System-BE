using System.Security.Claims;
using MediCore.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

[Authorize(Policy = "notifications.read")]
public sealed class NotificationHub(MediCoreDbContext db) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            !await db.Users.AsNoTracking().AnyAsync(x => x.Id == actor && x.IsActive, Context.ConnectionAborted))
        {
            Context.Abort(); return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(actor), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
    public static string GroupName(Guid userId) => $"user:{userId:N}";
}
