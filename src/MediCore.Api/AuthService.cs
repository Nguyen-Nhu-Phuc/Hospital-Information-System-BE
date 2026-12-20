using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MediCore.Contracts;
using MediCore.Application;
using MediCore.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace MediCore.Api;

public sealed class AuthService(UserManager<StaffUser> users, MediCoreDbContext db, IConfiguration config, IAuditContext auditContext)
{
    public async Task<AuthResponse?> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password)) throw new ArgumentException("Email and password are required.");
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive || await users.IsLockedOutAsync(user))
        {
            await RecordLoginAsync(user?.Id, "Denied", ct);
            return null;
        }
        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            await RecordLoginAsync(user.Id, "Denied", ct);
            return null;
        }
        await users.ResetAccessFailedCountAsync(user);
        db.AuditLogs.Add(new AuditLog { ActorId = user.Id, Action = "Login", ResourceType = "StaffUser", ResourceId = user.Id.ToString(), Outcome = "Success", CorrelationId = auditContext.CorrelationId });
        return await IssueAsync(user, Guid.NewGuid(), ct);
    }

    public async Task<AuthResponse?> RefreshAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("Refresh token is required.");
        var hash = Hash(token);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var session = await db.RefreshSessions.SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (session is null) return null;
        if (session.RevokedAt is not null)
        {
            await db.RefreshSessions.Where(x => x.FamilyId == session.FamilyId && x.RevokedAt == null)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, DateTimeOffset.UtcNow), ct);
            db.AuditLogs.Add(new AuditLog { ActorId = session.UserId, Action = "RefreshReplay", ResourceType = "RefreshSession", ResourceId = session.Id.ToString(), Outcome = "Denied", CorrelationId = auditContext.CorrelationId });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return null;
        }
        var user = await users.FindByIdAsync(session.UserId.ToString());
        if (session.ExpiresAt <= DateTimeOffset.UtcNow || user is null || !user.IsActive) return null;
        session.RevokedAt = DateTimeOffset.UtcNow;
        db.AuditLogs.Add(new AuditLog { ActorId = user.Id, Action = "Refresh", ResourceType = "RefreshSession", ResourceId = session.Id.ToString(), Outcome = "Success", CorrelationId = auditContext.CorrelationId });
        var response = await IssueAsync(user, session.FamilyId, ct);
        await transaction.CommitAsync(ct);
        return response;
    }

    public async Task LogoutAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        var hash = Hash(token);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var session = await db.RefreshSessions.SingleOrDefaultAsync(x => x.TokenHash == hash && x.RevokedAt == null, ct);
        if (session is null) return;
        session.RevokedAt = DateTimeOffset.UtcNow;
        db.AuditLogs.Add(new AuditLog { ActorId = session.UserId, Action = "Logout", ResourceType = "RefreshSession", ResourceId = session.Id.ToString(), Outcome = "Success", CorrelationId = auditContext.CorrelationId });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<AuthResponse> IssueAsync(StaffUser user, Guid family, CancellationToken ct)
    {
        var issuer = config["Jwt:Issuer"] ?? throw new InvalidOperationException("Jwt:Issuer is required.");
        var audience = config["Jwt:Audience"] ?? throw new InvalidOperationException("Jwt:Audience is required.");
        var key = config["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is required.");
        var expires = DateTimeOffset.UtcNow.AddMinutes(15);
        var claims = new List<Claim> { new(JwtRegisteredClaimNames.Sub, user.Id.ToString()), new(JwtRegisteredClaimNames.Email, user.Email ?? ""), new(ClaimTypes.NameIdentifier, user.Id.ToString()), new("security_stamp", await users.GetSecurityStampAsync(user)) };
        foreach (var role in await users.GetRolesAsync(user)) claims.Add(new Claim(ClaimTypes.Role, role));
        if (user.DepartmentId is Guid departmentId) claims.Add(new Claim("department_id", departmentId.ToString()));
        var jwt = new JwtSecurityToken(issuer, audience, claims, expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        db.RefreshSessions.Add(new RefreshSession { UserId = user.Id, TokenHash = Hash(refresh), FamilyId = family, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7) });
        await db.SaveChangesAsync(ct);
        return new AuthResponse(new JwtSecurityTokenHandler().WriteToken(jwt), refresh, expires);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private async Task RecordLoginAsync(Guid? userId, string outcome, CancellationToken ct)
    {
        db.AuditLogs.Add(new AuditLog { ActorId = userId, Action = "Login", ResourceType = "StaffUser", ResourceId = userId?.ToString(), Outcome = outcome, CorrelationId = auditContext.CorrelationId });
        await db.SaveChangesAsync(ct);
    }
}
