using MediCore.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public sealed class PermissionRequirement(string code) : IAuthorizationRequirement
{
    public string Code { get; } = code;
}

public sealed class PermissionHandler(MediCoreDbContext db) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var idText = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(idText, out var userId)) return;
        var permitted = await (from userRole in db.UserRoles
            join grant in db.RolePermissions on userRole.RoleId equals grant.RoleId
            join permission in db.Permissions on grant.PermissionId equals permission.Id
            where userRole.UserId == userId && permission.Code == requirement.Code
            select permission.Id).AnyAsync();
        if (permitted) context.Succeed(requirement);
    }
}
