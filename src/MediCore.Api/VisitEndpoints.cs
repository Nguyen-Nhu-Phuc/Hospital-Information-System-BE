using System.Security.Claims;
using MediCore.Application.Visits;
using MediCore.Contracts;
using MediCore.Domain.Visits;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class VisitEndpoints
{
    public static void MapVisitEndpoints(this RouteGroupBuilder api)
    {
        var patients = api.MapGroup("/patients").RequireAuthorization("patients.read");
        patients.MapGet("/", async (int? page, int? size, string? search, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var (number, count) = Page(page, size);
            var term = Search(search);
            var query = (await ScopedPatients(principal, db, ct)).Where(x => !x.IsArchived && (term == null || x.Code.Contains(term) || x.FullName.Contains(term))).OrderBy(x => x.Code);
            return Results.Ok(new Page<PatientResponse>(await query.Skip((number - 1) * count).Take(count).Select(x => new PatientResponse(x.Id, x.Code, x.FullName, x.DateOfBirth, x.Sex, x.Phone, x.Address, x.IsArchived)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
        });
        patients.MapGet("/duplicate-candidates", async (string fullName, DateOnly dateOfBirth, string? phone, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200 || phone?.Length > 30 || dateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow)) throw new ArgumentException("Valid name and date of birth are required.");
            var name = fullName.Trim(); var normalizedPhone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
            return Results.Ok(await db.Patients.AsNoTracking().Where(x => !x.IsArchived && x.FullName == name && x.DateOfBirth == dateOfBirth && (normalizedPhone == null || x.Phone == normalizedPhone)).OrderByDescending(x => x.CreatedAt).Take(10).Select(x => new { x.Id, x.Code, x.FullName, x.DateOfBirth, x.Phone }).ToListAsync(ct));
        }).RequireAuthorization("patients.write");
        patients.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var patient = await (await ScopedPatients(principal, db, ct)).Where(x => x.Id == id).Select(x => new PatientResponse(x.Id, x.Code, x.FullName, x.DateOfBirth, x.Sex, x.Phone, x.Address, x.IsArchived)).SingleOrDefaultAsync(ct);
            if (patient is null) return Results.NotFound();
            var contacts = await db.PatientContacts.AsNoTracking().Where(x => x.PatientId == id).Select(x => new ContactResponse(x.Id, x.Name, x.Relationship, x.Phone)).ToListAsync(ct);
            var insurance = await db.PatientInsurance.AsNoTracking().Where(x => x.PatientId == id).Select(x => new InsuranceResponse(x.Id, x.Provider, x.PolicyNumber, x.ExpiresOn)).ToListAsync(ct);
            return Results.Ok(new PatientDetailResponse(patient, contacts, insurance));
        });
        patients.MapPost("/", async (PatientCreateRequest request, VisitService service, CancellationToken ct) =>
        {
            var patient = await service.CreatePatientAsync(request, ct);
            return Results.Created($"/api/v1/patients/{patient.Id}", patient);
        }).RequireAuthorization("patients.write");
        patients.MapPut("/{id:guid}", async (Guid id, PatientUpdateRequest request, VisitService service, CancellationToken ct) => Results.Ok(await service.UpdatePatientAsync(id, request, ct))).RequireAuthorization("patients.write");
        patients.MapPost("/{id:guid}/archive", async (Guid id, VisitService service, CancellationToken ct) => { await service.ArchivePatientAsync(id, ct); return Results.NoContent(); }).RequireAuthorization("patients.write");
        patients.MapPost("/{id:guid}/contacts", async (Guid id, ContactInput request, VisitService service, CancellationToken ct) =>
        {
            var contactId = await service.AddContactAsync(id, request, ct);
            return Results.Created($"/api/v1/patients/{id}/contacts/{contactId}", new { Id = contactId });
        }).RequireAuthorization("patients.write");
        patients.MapPost("/{id:guid}/insurance", async (Guid id, InsuranceInput request, VisitService service, CancellationToken ct) =>
        {
            var insuranceId = await service.AddInsuranceAsync(id, request, ct);
            return Results.Created($"/api/v1/patients/{id}/insurance/{insuranceId}", new { Id = insuranceId });
        }).RequireAuthorization("patients.write");
        patients.MapPut("/{id:guid}/contacts/{contactId:guid}", async (Guid id, Guid contactId, ContactInput request, VisitService service, CancellationToken ct) =>
        {
            await service.UpdateContactAsync(id, contactId, request, ct);
            return Results.NoContent();
        }).RequireAuthorization("patients.write");
        patients.MapPut("/{id:guid}/insurance/{insuranceId:guid}", async (Guid id, Guid insuranceId, InsuranceInput request, VisitService service, CancellationToken ct) =>
        {
            await service.UpdateInsuranceAsync(id, insuranceId, request, ct);
            return Results.NoContent();
        }).RequireAuthorization("patients.write");
        patients.MapGet("/{id:guid}/encounters", async (Guid id, int? page, int? size, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await (await ScopedPatients(principal, db, ct)).AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
            var history = await ScopedEncounters(principal, db, ct);
            var (number, count) = Page(page, size);
            var query = history.Where(x => x.PatientId == id).OrderByDescending(x => x.CreatedAt);
            return Results.Ok(new Page<EncounterResponse>(await query.Skip((number - 1) * count).Take(count).Select(x => new EncounterResponse(x.Id, x.PatientId, x.DepartmentId, x.DoctorProfileId, x.AppointmentId, x.Status, null)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
        });

        var appointments = api.MapGroup("/appointments").RequireAuthorization("appointments.read");
        appointments.MapGet("/", async (int? page, int? size, DateOnly? date, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var (number, count) = Page(page, size);
            DateTimeOffset? startUtc = null, endUtc = null;
            if (date is DateOnly businessDate)
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
                startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(businessDate.ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
                endUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(businessDate.AddDays(1).ToDateTime(TimeOnly.MinValue), zone), TimeSpan.Zero);
            }
            var query = (await ScopedAppointments(principal, db, ct)).Where(x => (startUtc == null || x.StartsAt >= startUtc) && (endUtc == null || x.StartsAt < endUtc)).OrderByDescending(x => x.StartsAt);
            return Results.Ok(new Page<AppointmentResponse>(await query.Skip((number - 1) * count).Take(count).Select(x => new AppointmentResponse(x.Id, x.PatientId, x.DepartmentId, x.DoctorProfileId, x.StartsAt, x.EndsAt, x.Status)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
        });
        appointments.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            return await (await ScopedAppointments(principal, db, ct)).Where(x => x.Id == id).Select(x => new AppointmentResponse(x.Id, x.PatientId, x.DepartmentId, x.DoctorProfileId, x.StartsAt, x.EndsAt, x.Status)).SingleOrDefaultAsync(ct) is { } appointment ? Results.Ok(appointment) : Results.NotFound();
        });
        appointments.MapPost("/", async (AppointmentCreateRequest request, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanWriteDepartment(request.DepartmentId, principal, db, ct)) return Results.Forbid();
            var appointment = await service.ScheduleAsync(request, ct);
            return Results.Created($"/api/v1/appointments/{appointment.Id}", appointment);
        }).RequireAuthorization("appointments.write");
        appointments.MapPost("/{id:guid}/reschedule", async (Guid id, AppointmentRescheduleRequest request, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanWriteAppointment(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.RescheduleAsync(id, request, ct));
        }).RequireAuthorization("appointments.write");
        appointments.MapPost("/{id:guid}/check-in", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanWriteAppointment(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.CheckInAsync(id, Actor(principal), ct));
        }).RequireAuthorization("appointments.write");
        appointments.MapPost("/{id:guid}/cancel", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanWriteAppointment(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.CancelAppointmentAsync(id, false, ct));
        }).RequireAuthorization("appointments.write");
        appointments.MapPost("/{id:guid}/no-show", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanWriteAppointment(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.CancelAppointmentAsync(id, true, ct));
        }).RequireAuthorization("appointments.write");

        var encounters = api.MapGroup("/encounters").RequireAuthorization("encounters.read");
        encounters.MapGet("/", async (int? page, int? size, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var (number, count) = Page(page, size);
            var query = (await ScopedEncounters(principal, db, ct)).OrderByDescending(x => x.CreatedAt);
            return Results.Ok(new Page<EncounterResponse>(await query.Skip((number - 1) * count).Take(count).Select(x => new EncounterResponse(x.Id, x.PatientId, x.DepartmentId, x.DoctorProfileId, x.AppointmentId, x.Status, null)).ToListAsync(ct), number, count, await query.CountAsync(ct)));
        });
        encounters.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            return await (await ScopedEncounters(principal, db, ct)).Where(x => x.Id == id).Select(x => new EncounterResponse(x.Id, x.PatientId, x.DepartmentId, x.DoctorProfileId, x.AppointmentId, x.Status, null)).SingleOrDefaultAsync(ct) is { } encounter ? Results.Ok(encounter) : Results.NotFound();
        });
        encounters.MapPost("/", async (WalkInRequest request, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanWriteDepartment(request.DepartmentId, principal, db, ct)) return Results.Forbid();
            var encounter = await service.WalkInAsync(request.PatientId, request.DepartmentId, request.DoctorProfileId, Actor(principal), ct);
            return Results.Created($"/api/v1/encounters/{encounter.Id}", encounter);
        }).RequireAuthorization("encounters.write");
        encounters.MapPost("/{id:guid}/start", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await AssignedDoctor(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.MoveEncounterAsync(id, EncounterStatus.InProgress, Actor(principal), ct));
        }).RequireAuthorization("encounters.transition");
        encounters.MapPost("/{id:guid}/ready-for-discharge", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await AssignedDoctor(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.MoveEncounterAsync(id, EncounterStatus.ReadyForDischarge, Actor(principal), ct));
        }).RequireAuthorization("encounters.transition");
        encounters.MapPost("/{id:guid}/complete", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await AssignedDoctor(id, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.MoveEncounterAsync(id, EncounterStatus.Completed, Actor(principal), ct));
        }).RequireAuthorization("encounters.transition");
        encounters.MapPost("/{id:guid}/cancel", async (Guid id, ClaimsPrincipal principal, VisitService service, MediCoreDbContext db, CancellationToken ct) =>
        {
            var departmentId = await db.Encounters.Where(x => x.Id == id).Select(x => x.DepartmentId).SingleOrDefaultAsync(ct);
            if (!await CanWriteDepartment(departmentId, principal, db, ct)) return Results.Forbid();
            return Results.Ok(await service.MoveEncounterAsync(id, EncounterStatus.Cancelled, Actor(principal), ct));
        }).RequireAuthorization("encounters.write");

        api.MapGet("/queues", async (Guid departmentId, DateOnly? date, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct) =>
        {
            var scope = await DepartmentScope(principal, db, ct);
            if (scope is Guid own && own != departmentId) return Results.Forbid();
            var businessDate = date ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh")).DateTime);
            return Results.Ok(await db.QueueTickets.AsNoTracking().Where(x => x.DepartmentId == departmentId && x.BusinessDate == businessDate).OrderBy(x => x.Number).Take(100).Select(x => new { x.Id, x.EncounterId, x.Number, x.BusinessDate }).ToListAsync(ct));
        }).RequireAuthorization("queue.read");
    }

    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ? actor : throw new ArgumentException("Invalid actor.");
    private static (int Number, int Size) Page(int? page, int? size)
    {
        if (page is < 1 || size is < 1 or > 100) throw new ArgumentException("Page and size must be positive; size cannot exceed 100.");
        return (page ?? 1, size ?? 20);
    }
    private static string? Search(string? text)
    {
        if (text?.Length > 100) throw new ArgumentException("Search term too long.");
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
    private static async Task<Guid?> DepartmentScope(ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var wide = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor && (role.Name == "SuperAdmin" || role.Name == "HospitalManager") select role.Id).AnyAsync(ct);
        return wide ? null : await db.Users.AsNoTracking().Where(x => x.Id == actor).Select(x => x.DepartmentId).SingleOrDefaultAsync(ct) ?? Guid.Empty;
    }
    private static async Task<IQueryable<Patient>> ScopedPatients(ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var roles = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
        var query = db.Patients.AsNoTracking();
        if (roles.Any(x => x is "SuperAdmin" or "HospitalManager" or "Receptionist")) return query;
        if (roles.Contains("Doctor")) return query.Where(p => db.Encounters.Any(e => e.PatientId == p.Id && e.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == e.DoctorProfileId && db.Employees.Any(employee => employee.Id == d.EmployeeId && employee.UserId == actor))));
        if (roles.Contains("Nurse"))
        {
            var department = await DepartmentScope(principal, db, ct);
            return query.Where(p => department != null && db.Encounters.Any(e => e.PatientId == p.Id && e.DepartmentId == department));
        }
        return query.Where(_ => false);
    }
    private static async Task<IQueryable<Encounter>> ScopedEncounters(ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var roles = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
        var query = db.Encounters.AsNoTracking();
        if (roles.Contains("SuperAdmin")) return query;
        if (roles.Contains("Doctor")) return query.Where(e => e.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == e.DoctorProfileId && db.Employees.Any(employee => employee.Id == d.EmployeeId && employee.UserId == actor)));
        var department = await DepartmentScope(principal, db, ct);
        if (roles.Any(x => x is "Nurse" or "Receptionist")) return query.Where(e => department != null && e.DepartmentId == department);
        return query.Where(_ => false);
    }
    private static async Task<IQueryable<Appointment>> ScopedAppointments(ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var roles = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor select role.Name).ToListAsync(ct);
        var query = db.Appointments.AsNoTracking();
        if (roles.Any(x => x is "SuperAdmin" or "HospitalManager")) return query;
        if (roles.Contains("Doctor")) return query.Where(a => db.DoctorProfiles.Any(d => d.Id == a.DoctorProfileId && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == actor)));
        var department = await DepartmentScope(principal, db, ct);
        return query.Where(a => department != null && a.DepartmentId == department);
    }
    private static async Task<bool> CanWriteDepartment(Guid departmentId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        if (departmentId == Guid.Empty) return false;
        var actor = Actor(principal);
        var admin = await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor && role.Name == "SuperAdmin" select role.Id).AnyAsync(ct);
        return admin || await DepartmentScope(principal, db, ct) == departmentId;
    }
    private static async Task<bool> CanWriteAppointment(Guid appointmentId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var department = await db.Appointments.AsNoTracking().Where(x => x.Id == appointmentId).Select(x => x.DepartmentId).SingleOrDefaultAsync(ct);
        return await CanWriteDepartment(department, principal, db, ct);
    }
    private static async Task<bool> AssignedDoctor(Guid encounterId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        if (await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor && role.Name == "SuperAdmin" select role.Id).AnyAsync(ct)) return true;
        return await db.Encounters.AnyAsync(x => x.Id == encounterId && x.DoctorProfileId != null && db.DoctorProfiles.Any(d => d.Id == x.DoctorProfileId && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == actor)), ct);
    }
}
