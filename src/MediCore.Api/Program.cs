using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using MediCore.Api;
using MediCore.Application;
using MediCore.Application.Visits;
using MediCore.Application.Clinical;
using MediCore.Application.Pharmacy;
using MediCore.Application.Billing;
using MediCore.Application.Helpdesk;
using MediCore.Application.Laboratory;
using MediCore.Application.Radiology;
using MediCore.Contracts;
using MediCore.Domain.Organization;
using MediCore.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;

LocalEnvironment.LoadIfDevelopment();
var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("DefaultConnection") ?? builder.Configuration.GetConnectionString("MediCore") ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required.");
var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is required.");
if (Encoding.UTF8.GetByteCount(jwtKey) < 32) throw new InvalidOperationException("Jwt:Key must contain at least 32 UTF-8 bytes.");
var issuer = builder.Configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Jwt:Issuer is required.");
var audience = builder.Configuration["Jwt:Audience"] ?? throw new InvalidOperationException("Jwt:Audience is required.");
builder.Host.UseSerilog((context, logger) => logger.ReadFrom.Configuration(context.Configuration).WriteTo.Console());
builder.Services.AddDbContext<MediCoreDbContext>(options => options.UseSqlServer(connection));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditContext, HttpAuditContext>();
builder.Services.AddScoped<IVisitStore, VisitStore>();
builder.Services.AddScoped<VisitService>();
builder.Services.AddScoped<IClinicalStore, ClinicalStore>();
builder.Services.AddScoped<ClinicalService>();
builder.Services.AddScoped<IPharmacyStore, PharmacyStore>();
builder.Services.AddScoped<PharmacyService>();
builder.Services.AddScoped<IBillingStore, BillingStore>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<IHelpdeskStore, HelpdeskStore>();
builder.Services.AddScoped<HelpdeskService>();
builder.Services.AddScoped<ILabStore, LabStore>();
builder.Services.AddScoped<LabService>();
builder.Services.AddScoped<IRadiologyStore, RadiologyStore>();
builder.Services.AddScoped<RadiologyService>();
builder.Services.AddSignalR();
builder.Services.AddHostedService<NotificationDispatcher>();
builder.Services.AddIdentityCore<StaffUser>(options => { options.Password.RequiredLength = 12; options.Password.RequireNonAlphanumeric = true; options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15); options.Lockout.MaxFailedAccessAttempts = 5; })
    .AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<MediCoreDbContext>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters { ValidateIssuer = true, ValidIssuer = issuer, ValidateAudience = true, ValidAudience = audience, ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)), ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30), RoleClaimType = ClaimTypes.Role };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<StaffUser>>();
            var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = id is null ? null : await users.FindByIdAsync(id);
            if (user is null || !user.IsActive || context.Principal?.FindFirstValue("security_stamp") != await users.GetSecurityStampAsync(user)) context.Fail("Account is inactive or token is revoked.");
        }
    };
});
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    options.AddPolicy("OrganizationRead", p => p.Requirements.Add(new PermissionRequirement("organization.read")));
    options.AddPolicy("OrganizationWrite", p => p.Requirements.Add(new PermissionRequirement("organization.write")));
    options.AddPolicy("IdentityAdmin", p => p.Requirements.Add(new PermissionRequirement("identity.manage")));
    foreach (var code in new[] { "patients.read", "patients.write", "appointments.read", "appointments.write", "encounters.read", "encounters.write", "encounters.transition", "queue.read", "clinical.read", "clinical.vitals.write", "clinical.records.write", "clinical.sign", "pharmacy.read", "pharmacy.catalog.write", "pharmacy.stock.write", "pharmacy.prescribe", "pharmacy.dispense", "billing.read", "billing.write", "reports.read", "reports.export", "helpdesk.read", "helpdesk.create", "helpdesk.manage", "audit.read", "lab.read", "lab.catalog.write", "lab.order", "lab.process", "lab.verify", "radiology.read", "radiology.catalog.write", "radiology.order", "radiology.process", "radiology.verify", "notifications.read" })
        options.AddPolicy(code, p => p.Requirements.Add(new PermissionRequirement(code)));
});
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Components ??= new OpenApiComponents();
    document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
    document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    };
    foreach (var (path, item) in document.Paths)
    {
        if (path is "/api/v1/auth/login" or "/api/v1/auth/refresh" or "/health/live") continue;
        if (item.Operations is null) continue;
        foreach (var operation in item.Operations.Values)
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] });
        }
    }
    return Task.CompletedTask;
}));
builder.Services.AddHealthChecks().AddDbContextCheck<MediCoreDbContext>("database");
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.RejectionStatusCode = 429;
});
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
if (args.Contains("--seed", StringComparer.OrdinalIgnoreCase))
{
    await IdentitySeed.RunAsync(app.Services, app.Configuration);
    return;
}
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseHsts();
app.UseHttpsRedirection();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi().RequireAuthorization("IdentityAdmin");
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready").RequireAuthorization("IdentityAdmin");

var api = app.MapGroup("/api/v1");
api.MapVisitEndpoints();
api.MapClinicalEndpoints();
api.MapPharmacyEndpoints();
api.MapBillingEndpoints();
api.MapReportEndpoints();
api.MapHelpdeskEndpoints();
api.MapAuditEndpoints();
api.MapLabEndpoints();
api.MapRadiologyEndpoints();
api.MapNotificationEndpoints();
var auth = api.MapGroup("/auth");
auth.MapPost("/login", async (LoginRequest request, AuthService service, CancellationToken ct) =>
    await service.LoginAsync(request, ct) is { } result ? Results.Ok(result) : Results.Unauthorized()).AllowAnonymous().RequireRateLimiting("auth");
auth.MapPost("/refresh", async (RefreshRequest request, AuthService service, CancellationToken ct) =>
    await service.RefreshAsync(request.RefreshToken, ct) is { } result ? Results.Ok(result) : Results.Unauthorized()).AllowAnonymous().RequireRateLimiting("auth");
auth.MapPost("/logout", async (RefreshRequest request, AuthService service, CancellationToken ct) => { await service.LogoutAsync(request.RefreshToken, ct); return Results.NoContent(); });
auth.MapGet("/me", async (ClaimsPrincipal principal, UserManager<StaffUser> users) =>
{
    var user = await users.GetUserAsync(principal);
    return user is null || !user.IsActive ? Results.Unauthorized() : Results.Ok(new { user.Id, user.Email, user.DepartmentId, Roles = await users.GetRolesAsync(user) });
});
auth.MapPost("/change-password", async (ChangePasswordRequest request, ClaimsPrincipal principal, UserManager<StaffUser> users, MediCoreDbContext db, CancellationToken ct) =>
{
    var user = await users.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
    if (!result.Succeeded) return Results.ValidationProblem(result.Errors.ToDictionary(x => x.Code, x => new[] { x.Description }));
    await db.RefreshSessions.Where(x => x.UserId == user.Id && x.RevokedAt == null).ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, DateTimeOffset.UtcNow), ct);
    return Results.NoContent();
});

var staff = api.MapGroup("/users").RequireAuthorization("IdentityAdmin");
staff.MapGet("/", async (int? page, int? size, MediCoreDbContext db, CancellationToken ct) =>
{
    var (number, count) = Paging(page, size);
    var query = db.Users.AsNoTracking().OrderBy(x => x.Email);
    return Results.Ok(new Page<object>(await query.Skip((number - 1) * count).Take(count)
        .Select(x => new UserSummary(x.Id, x.Email ?? "", x.DepartmentId, x.IsActive)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
});
staff.MapPost("/", async (CreateUserRequest request, UserManager<StaffUser> users, RoleManager<IdentityRole<Guid>> roles, MediCoreDbContext db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Role) || string.IsNullOrWhiteSpace(request.Password)) throw new ArgumentException("Email, role and password are required.");
    if (!await roles.RoleExistsAsync(request.Role)) return Results.BadRequest(new { error = "Unknown role." });
    if (request.DepartmentId is Guid departmentId && !await db.Departments.AnyAsync(x => x.Id == departmentId && x.IsActive, ct)) return Results.BadRequest(new { error = "Active department required." });
    var user = new StaffUser { UserName = request.Email.Trim(), Email = request.Email.Trim(), DepartmentId = request.DepartmentId, EmailConfirmed = true, LockoutEnabled = true };
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var result = await users.CreateAsync(user, request.Password);
    if (!result.Succeeded) return Results.ValidationProblem(result.Errors.ToDictionary(x => x.Code, x => new[] { x.Description }));
    var assigned = await users.AddToRoleAsync(user, request.Role);
    if (!assigned.Succeeded) throw new InvalidOperationException("Could not assign role to new user.");
    await transaction.CommitAsync(ct);
    return Results.Created($"/api/v1/users/{user.Id}", new UserSummary(user.Id, user.Email ?? "", user.DepartmentId, user.IsActive));
});
staff.MapPut("/{id:guid}/state", async (Guid id, UserStateRequest request, UserManager<StaffUser> users, MediCoreDbContext db, CancellationToken ct) =>
{
    var user = await users.FindByIdAsync(id.ToString());
    if (user is null) return Results.NotFound();
    user.IsActive = request.IsActive;
    var result = await users.UpdateAsync(user);
    if (!result.Succeeded) throw new InvalidOperationException("Could not update account state.");
    if (!request.IsActive) await db.RefreshSessions.Where(x => x.UserId == id && x.RevokedAt == null).ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, DateTimeOffset.UtcNow), ct);
    return Results.Ok(new UserSummary(user.Id, user.Email ?? "", user.DepartmentId, user.IsActive));
});
staff.MapPost("/{id:guid}/reset-password", async (Guid id, AdminResetPasswordRequest request, UserManager<StaffUser> users, MediCoreDbContext db, CancellationToken ct) =>
{
    var user = await users.FindByIdAsync(id.ToString());
    if (user is null) return Results.NotFound();
    var token = await users.GeneratePasswordResetTokenAsync(user);
    var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
    if (!result.Succeeded) return Results.ValidationProblem(result.Errors.ToDictionary(x => x.Code, x => new[] { x.Description }));
    await db.RefreshSessions.Where(x => x.UserId == id && x.RevokedAt == null).ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, DateTimeOffset.UtcNow), ct);
    return Results.NoContent();
});
staff.MapPut("/{id:guid}/roles", async (Guid id, SetUserRolesRequest request, ClaimsPrincipal principal, UserManager<StaffUser> users, MediCoreDbContext db, CancellationToken ct) =>
{
    if (request.Roles is null || request.Roles.Count == 0 || request.Roles.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("At least one valid role is required.");
    var desired = request.Roles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    if (principal.FindFirstValue(ClaimTypes.NameIdentifier) == id.ToString() && !desired.Contains("SuperAdmin", StringComparer.OrdinalIgnoreCase))
        throw new ArgumentException("Cannot remove your own SuperAdmin role.");
    var user = await users.FindByIdAsync(id.ToString());
    if (user is null) return Results.NotFound();
    var known = await db.Roles.Where(x => x.Name != null && desired.Contains(x.Name)).Select(x => x.Name).ToListAsync(ct);
    if (known.Count != desired.Length) throw new ArgumentException("Unknown role.");
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var current = await users.GetRolesAsync(user);
    var removed = await users.RemoveFromRolesAsync(user, current.Except(desired, StringComparer.OrdinalIgnoreCase));
    if (!removed.Succeeded) throw new InvalidOperationException("Could not remove roles.");
    var added = await users.AddToRolesAsync(user, desired.Except(current, StringComparer.OrdinalIgnoreCase));
    if (!added.Succeeded) throw new InvalidOperationException("Could not add roles.");
    var stamp = await users.UpdateSecurityStampAsync(user);
    if (!stamp.Succeeded) throw new InvalidOperationException("Could not revoke existing access tokens.");
    await db.RefreshSessions.Where(x => x.UserId == id && x.RevokedAt == null).ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, DateTimeOffset.UtcNow), ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { user.Id, Roles = desired });
});
api.MapGet("/roles", async (MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.Roles.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(ct))).RequireAuthorization("IdentityAdmin");
api.MapGet("/permissions", async (MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.Permissions.AsNoTracking().OrderBy(x => x.Code).Select(x => new { x.Id, x.Code }).ToListAsync(ct))).RequireAuthorization("IdentityAdmin");
api.MapPut("/roles/{id:guid}/permissions", async (Guid id, SetRolePermissionsRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    if (request.Permissions is null || request.Permissions.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Permission codes must be valid.");
    var role = await db.Roles.FindAsync([id], ct);
    if (role is null) return Results.NotFound();
    var desired = request.Permissions.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    if (role.Name == "SuperAdmin" && !desired.Contains("identity.manage", StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("SuperAdmin must retain identity.manage.");
    var permissions = await db.Permissions.Where(x => desired.Contains(x.Code)).ToListAsync(ct);
    if (permissions.Count != desired.Length) throw new ArgumentException("Unknown permission.");
    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var existing = await db.RolePermissions.Where(x => x.RoleId == id).ToListAsync(ct);
    db.RolePermissions.RemoveRange(existing.Where(x => !permissions.Any(p => p.Id == x.PermissionId)));
    foreach (var permission in permissions.Where(p => !existing.Any(x => x.PermissionId == p.Id)))
        db.RolePermissions.Add(new RolePermission { RoleId = id, PermissionId = permission.Id });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Ok(new { RoleId = id, Permissions = desired });
}).RequireAuthorization("IdentityAdmin");

var departments = api.MapGroup("/departments").RequireAuthorization("OrganizationRead");
departments.MapGet("/", async (int? page, int? size, string? search, MediCoreDbContext db, CancellationToken ct) =>
{
    var (number, count) = Paging(page, size);
    var term = SearchTerm(search);
    var query = db.Departments.AsNoTracking().Where(x => term == null || x.Code.Contains(term) || x.Name.Contains(term)).OrderBy(x => x.Code);
    return Results.Ok(new Page<DepartmentResponse>(await query.Skip((number - 1) * count).Take(count).Select(x => new DepartmentResponse(x.Id, x.Code, x.Name, x.IsActive)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
});
departments.MapGet("/{id:guid}", async (Guid id, MediCoreDbContext db, CancellationToken ct) =>
    await db.Departments.AsNoTracking().Where(x => x.Id == id).Select(x => new DepartmentResponse(x.Id, x.Code, x.Name, x.IsActive)).SingleOrDefaultAsync(ct) is { } item ? Results.Ok(item) : Results.NotFound());
departments.MapPost("/", async (DepartmentRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    var entity = new Department(request.Code, request.Name);
    if (!request.IsActive) entity.Update(request.Code, request.Name, false);
    db.Departments.Add(entity);
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/departments/{entity.Id}", new DepartmentResponse(entity.Id, entity.Code, entity.Name, entity.IsActive));
}).RequireAuthorization("OrganizationWrite");
departments.MapPut("/{id:guid}", async (Guid id, DepartmentRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    var entity = await db.Departments.FindAsync([id], ct);
    if (entity is null) return Results.NotFound();
    entity.Update(request.Code, request.Name, request.IsActive);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new DepartmentResponse(entity.Id, entity.Code, entity.Name, entity.IsActive));
}).RequireAuthorization("OrganizationWrite");

var employees = api.MapGroup("/employees").RequireAuthorization("OrganizationRead");
employees.MapGet("/", async (int? page, int? size, string? search, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
{
    var (number, count) = Paging(page, size); var term = SearchTerm(search);
    var scope = await ScopeDepartment(principal, db, ct);
    var query = db.Employees.AsNoTracking().Where(x => (scope == null || x.DepartmentId == scope) && (term == null || x.Code.Contains(term) || x.FullName.Contains(term))).OrderBy(x => x.Code);
    return Results.Ok(new Page<EmployeeResponse>(await query.Skip((number - 1) * count).Take(count).Select(x => new EmployeeResponse(x.Id, x.DepartmentId, x.Code, x.FullName, x.UserId, x.IsActive)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
});
employees.MapPost("/", async (EmployeeRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    if (!await db.Departments.AnyAsync(x => x.Id == request.DepartmentId && x.IsActive, ct)) return Results.BadRequest(new { error = "Active department required." });
    var entity = new Employee(request.DepartmentId, request.Code, request.FullName, request.UserId);
    db.Employees.Add(entity); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/employees/{entity.Id}", new { entity.Id, entity.Code, entity.FullName, entity.DepartmentId });
}).RequireAuthorization("OrganizationWrite");
employees.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
{
    var scope = await ScopeDepartment(principal, db, ct);
    return await db.Employees.AsNoTracking().Where(x => x.Id == id && (scope == null || x.DepartmentId == scope)).Select(x => new EmployeeResponse(x.Id, x.DepartmentId, x.Code, x.FullName, x.UserId, x.IsActive)).SingleOrDefaultAsync(ct) is { } item ? Results.Ok(item) : Results.NotFound();
});
employees.MapPut("/{id:guid}", async (Guid id, EmployeeUpdateRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    var entity = await db.Employees.FindAsync([id], ct);
    if (entity is null) return Results.NotFound();
    if (!await db.Departments.AnyAsync(x => x.Id == request.DepartmentId && x.IsActive, ct)) return Results.BadRequest(new { error = "Active department required." });
    entity.Update(request.DepartmentId, request.Code, request.FullName, request.UserId, request.IsActive);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new EmployeeResponse(entity.Id, entity.DepartmentId, entity.Code, entity.FullName, entity.UserId, entity.IsActive));
}).RequireAuthorization("OrganizationWrite");

var services = api.MapGroup("/services").RequireAuthorization("OrganizationRead");
var doctors = api.MapGroup("/doctors").RequireAuthorization("OrganizationRead");
doctors.MapGet("/", async (int? page, int? size, string? search, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
{
    var (number, count) = Paging(page, size); var term = SearchTerm(search);
    var scope = await ScopeDepartment(principal, db, ct);
    var query = db.DoctorProfiles.AsNoTracking().Where(x => (scope == null || db.Employees.Any(e => e.Id == x.EmployeeId && e.DepartmentId == scope)) && (term == null || x.LicenseNumber.Contains(term) || x.Specialty.Contains(term))).OrderBy(x => x.LicenseNumber);
    return Results.Ok(new Page<DoctorResponse>(await query.Skip((number - 1) * count).Take(count)
        .Select(x => new DoctorResponse(x.Id, x.EmployeeId, x.LicenseNumber, x.Specialty)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
});
doctors.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
{
    var scope = await ScopeDepartment(principal, db, ct);
    return await db.DoctorProfiles.AsNoTracking().Where(x => x.Id == id && (scope == null || db.Employees.Any(e => e.Id == x.EmployeeId && e.DepartmentId == scope))).Select(x => new DoctorResponse(x.Id, x.EmployeeId, x.LicenseNumber, x.Specialty)).SingleOrDefaultAsync(ct) is { } item ? Results.Ok(item) : Results.NotFound();
});
doctors.MapPost("/", async (DoctorRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    if (!await db.Employees.AnyAsync(x => x.Id == request.EmployeeId && x.IsActive, ct)) return Results.BadRequest(new { error = "Active employee required." });
    var doctor = new DoctorProfile(request.EmployeeId, request.LicenseNumber, request.Specialty);
    db.DoctorProfiles.Add(doctor); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/doctors/{doctor.Id}", new DoctorResponse(doctor.Id, doctor.EmployeeId, doctor.LicenseNumber, doctor.Specialty));
}).RequireAuthorization("OrganizationWrite");
doctors.MapPut("/{id:guid}", async (Guid id, DoctorRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    var entity = await db.DoctorProfiles.FindAsync([id], ct);
    if (entity is null) return Results.NotFound();
    if (entity.EmployeeId != request.EmployeeId) throw new ArgumentException("Doctor employee association cannot be changed.");
    entity.Update(request.LicenseNumber, request.Specialty);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new DoctorResponse(entity.Id, entity.EmployeeId, entity.LicenseNumber, entity.Specialty));
}).RequireAuthorization("OrganizationWrite");
services.MapGet("/", async (int? page, int? size, string? search, MediCoreDbContext db, CancellationToken ct) =>
{
    var (number, count) = Paging(page, size); var term = SearchTerm(search);
    var query = db.Services.AsNoTracking().Where(x => term == null || x.Code.Contains(term) || x.Name.Contains(term)).OrderBy(x => x.Code);
    return Results.Ok(new Page<ServiceResponse>(await query.Skip((number - 1) * count).Take(count)
        .Select(x => new ServiceResponse(x.Id, x.Code, x.Name, x.IsActive)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
});
services.MapGet("/{id:guid}", async (Guid id, MediCoreDbContext db, CancellationToken ct) =>
    await db.Services.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Code, x.Name, x.IsActive }).SingleOrDefaultAsync(ct) is { } item ? Results.Ok(item) : Results.NotFound());
services.MapPost("/", async (ServiceRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    var entity = new Service(request.Code, request.Name); db.Services.Add(entity); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/v1/services/{entity.Id}", new { entity.Id, entity.Code, entity.Name });
}).RequireAuthorization("OrganizationWrite");
services.MapPut("/{id:guid}", async (Guid id, ServiceUpdateRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    var entity = await db.Services.FindAsync([id], ct);
    if (entity is null) return Results.NotFound();
    entity.Update(request.Code, request.Name, request.IsActive);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { entity.Id, entity.Code, entity.Name, entity.IsActive });
}).RequireAuthorization("OrganizationWrite");
services.MapPost("/{id:guid}/prices", async (Guid id, PriceRequest request, MediCoreDbContext db, CancellationToken ct) =>
{
    if (!await db.Services.AnyAsync(x => x.Id == id && x.IsActive, ct)) return Results.NotFound();
    var price = new ServicePrice(id, request.Amount, request.EffectiveFrom, request.EffectiveTo);
    await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
    if (await db.ServicePrices.AnyAsync(x => x.ServiceId == id && x.EffectiveFrom < (price.EffectiveTo ?? DateTimeOffset.MaxValue) && (x.EffectiveTo ?? DateTimeOffset.MaxValue) > price.EffectiveFrom, ct))
        return Results.Conflict(new { error = "Service price period overlaps an existing price." });
    db.ServicePrices.Add(price); await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return Results.Created($"/api/v1/services/{id}/prices/{price.Id}", new { price.Id, price.Amount, price.EffectiveFrom, price.EffectiveTo });
}).RequireAuthorization("OrganizationWrite");
services.MapGet("/{id:guid}/prices", async (Guid id, MediCoreDbContext db, CancellationToken ct) => Results.Ok(await db.ServicePrices.AsNoTracking().Where(x => x.ServiceId == id).OrderByDescending(x => x.EffectiveFrom).Take(100).Select(x => new { x.Id, x.Amount, x.EffectiveFrom, x.EffectiveTo }).ToListAsync(ct)));

app.Run();

static (int Page, int Size) Paging(int? page, int? size)
{
    if (page is < 1 || size is < 1 or > 100) throw new ArgumentException("Page must be positive and size must be 1 through 100.");
    return (page ?? 1, size ?? 20);
}

static string? SearchTerm(string? input)
{
    if (input is null) return null;
    var term = input.Trim();
    if (term.Length > 100) throw new ArgumentException("Search term must be at most 100 characters.");
    return term.Length == 0 ? null : term;
}

static async Task<Guid?> ScopeDepartment(ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
{
    if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Guid.Empty;
    var organizationWide = await (from grant in db.UserRoles
        join role in db.Roles on grant.RoleId equals role.Id
        where grant.UserId == userId && (role.Name == "SuperAdmin" || role.Name == "HospitalManager")
        select role.Id).AnyAsync(ct);
    if (organizationWide) return null;
    return await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.DepartmentId).SingleOrDefaultAsync(ct) ?? Guid.Empty;
}

record UserSummary(Guid Id, string Email, Guid? DepartmentId, bool IsActive);
record ServiceResponse(Guid Id, string Code, string Name, bool IsActive);
