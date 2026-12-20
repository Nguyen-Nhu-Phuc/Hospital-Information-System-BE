using System.Security.Claims;
using MediCore.Application;

namespace MediCore.Api;

public sealed class HttpAuditContext(IHttpContextAccessor accessor) : IAuditContext
{
    public Guid? ActorId => Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    public string CorrelationId => accessor.HttpContext?.TraceIdentifier ?? "system";
}
