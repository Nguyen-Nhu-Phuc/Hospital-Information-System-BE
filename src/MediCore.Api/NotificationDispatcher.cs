using MediCore.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public sealed class NotificationDispatcher(IServiceScopeFactory scopeFactory, IHubContext<NotificationHub> hub, ILogger<NotificationDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<MediCoreDbContext>();
                var pending = await db.UserNotifications.Where(x => x.DispatchedAt == null).OrderBy(x => x.CreatedAt).Take(100).ToListAsync(stoppingToken);
                foreach (var item in pending)
                {
                    await hub.Clients.Group(NotificationHub.GroupName(item.UserId)).SendAsync("notificationAvailable", new { item.Id, item.Kind, item.ResourceType, item.ResourceId, item.CreatedAt }, stoppingToken);
                    item.MarkDispatched();
                }
                if (pending.Count > 0) await db.SaveChangesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Notification delivery retry scheduled"); }
        }
    }
}
