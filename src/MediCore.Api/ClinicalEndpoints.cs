using System.Security.Claims;
using MediCore.Application.Clinical;
using MediCore.Contracts;
using MediCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class ClinicalEndpoints
{
    public static void MapClinicalEndpoints(this RouteGroupBuilder api)
    {
        var encounters = api.MapGroup("/encounters/{encounterId:guid}").RequireAuthorization("clinical.read");
        encounters.MapGet("/vital-signs", async (Guid encounterId, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanRead(encounterId, principal, db, ct)) return Results.NotFound();
            var items = await db.VitalSigns.AsNoTracking().Where(x => x.EncounterId == encounterId).OrderByDescending(x => x.RecordedAt).Take(100).Select(x => new { x.Id, x.RecordedAt, x.RecordedBy, x.SystolicMmHg, x.DiastolicMmHg, x.HeartRatePerMinute, x.TemperatureCelsius, x.OxygenSaturationPercent }).ToListAsync(ct);
            await AuditRead(db, http, principal, "VitalSign", encounterId, ct);
            return Results.Ok(items);
        });
        encounters.MapPost("/vital-signs", async (Guid encounterId, VitalSignRequest request, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) =>
        {
            var id = await service.RecordVitalsAsync(encounterId, Actor(principal), request, ct);
            return Results.Created($"/api/v1/encounters/{encounterId}/vital-signs/{id}", new { Id = id });
        }).RequireAuthorization("clinical.vitals.write");
        encounters.MapGet("/allergies", async (Guid encounterId, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanRead(encounterId, principal, db, ct)) return Results.NotFound();
            var patientId = await db.Encounters.Where(x => x.Id == encounterId).Select(x => x.PatientId).SingleAsync(ct);
            var items = await db.Allergies.AsNoTracking().Where(x => x.PatientId == patientId).OrderByDescending(x => x.RecordedAt).Select(x => new { x.Id, x.Substance, x.Reaction, x.Severity, x.RecordedAt, x.EncounterId }).ToListAsync(ct);
            await AuditRead(db, http, principal, "Allergy", patientId, ct);
            return Results.Ok(items);
        });
        encounters.MapPost("/allergies", async (Guid encounterId, AllergyRequest request, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) =>
        {
            var id = await service.RecordAllergyAsync(encounterId, Actor(principal), request, ct);
            return Results.Created($"/api/v1/encounters/{encounterId}/allergies/{id}", new { Id = id });
        }).RequireAuthorization("clinical.vitals.write");
        encounters.MapGet("/medical-records", async (Guid encounterId, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanRead(encounterId, principal, db, ct)) return Results.NotFound();
            var record = await db.MedicalRecords.AsNoTracking().Where(x => x.EncounterId == encounterId).Select(x => new { x.Id, x.EncounterId, x.AuthorId, x.Symptoms, x.History, x.Examination, x.TreatmentNotes, x.SignedAt }).SingleOrDefaultAsync(ct);
            await AuditRead(db, http, principal, "MedicalRecord", encounterId, ct);
            return record is null ? Results.NotFound() : Results.Ok(record);
        });
        encounters.MapPost("/medical-records", async (Guid encounterId, ClinicalRecordRequest request, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) =>
        {
            var id = await service.CreateRecordAsync(encounterId, Actor(principal), request, ct);
            return Results.Created($"/api/v1/medical-records/{id}", new { Id = id });
        }).RequireAuthorization("clinical.records.write");
        encounters.MapGet("/diagnoses", async (Guid encounterId, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (!await CanRead(encounterId, principal, db, ct)) return Results.NotFound();
            var items = await db.Diagnoses.AsNoTracking().Where(x => x.EncounterId == encounterId).OrderBy(x => x.RecordedAt).Select(x => new { x.Id, x.Icd10Code, x.Note, x.RecordedAt }).ToListAsync(ct);
            await AuditRead(db, http, principal, "Diagnosis", encounterId, ct);
            return Results.Ok(items);
        });
        encounters.MapPost("/diagnoses", async (Guid encounterId, DiagnosisRequest request, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) =>
        {
            var id = await service.AddDiagnosisAsync(encounterId, Actor(principal), request, ct);
            return Results.Created($"/api/v1/encounters/{encounterId}/diagnoses/{id}", new { Id = id });
        }).RequireAuthorization("clinical.records.write");

        var records = api.MapGroup("/medical-records").RequireAuthorization("clinical.read");
        records.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            var record = await db.MedicalRecords.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.EncounterId, x.AuthorId, x.Symptoms, x.History, x.Examination, x.TreatmentNotes, x.SignedAt }).SingleOrDefaultAsync(ct);
            if (record is null || !await CanRead(record.EncounterId, principal, db, ct)) return Results.NotFound();
            await AuditRead(db, http, principal, "MedicalRecord", id, ct);
            return Results.Ok(record);
        });
        records.MapGet("/{id:guid}/versions", async (Guid id, ClaimsPrincipal principal, HttpContext http, MediCoreDbContext db, CancellationToken ct) =>
        {
            var encounterId = await db.MedicalRecords.AsNoTracking().Where(x => x.Id == id).Select(x => x.EncounterId).SingleOrDefaultAsync(ct);
            if (encounterId == Guid.Empty || !await CanRead(encounterId, principal, db, ct)) return Results.NotFound();
            var versions = await db.MedicalRecordVersions.AsNoTracking().Where(x => x.MedicalRecordId == id).OrderBy(x => x.VersionNumber).Select(x => new { x.Id, x.VersionNumber, x.AuthorId, x.Reason, x.Symptoms, x.History, x.Examination, x.TreatmentNotes, x.CreatedAt }).ToListAsync(ct);
            await AuditRead(db, http, principal, "MedicalRecordVersion", id, ct);
            return Results.Ok(versions);
        });
        records.MapPut("/{id:guid}", async (Guid id, ClinicalRecordRequest request, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) => { await service.UpdateRecordAsync(id, Actor(principal), request, ct); return Results.NoContent(); }).RequireAuthorization("clinical.records.write");
        records.MapPost("/{id:guid}/sign", async (Guid id, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) => { await service.SignAsync(id, Actor(principal), ct); return Results.NoContent(); }).RequireAuthorization("clinical.sign");
        records.MapPost("/{id:guid}/amend", async (Guid id, AmendmentRequest request, ClaimsPrincipal principal, ClinicalService service, CancellationToken ct) => Results.Ok(new { VersionNumber = await service.AmendAsync(id, Actor(principal), request, ct) })).RequireAuthorization("clinical.records.write");
        api.MapGet("/icd10-codes", async (string? search, MediCoreDbContext db, CancellationToken ct) =>
        {
            if (search?.Length > 100) throw new ArgumentException("Search term too long.");
            var term = search?.Trim();
            return Results.Ok(await db.Icd10Codes.AsNoTracking().Where(x => term == null || x.Code.Contains(term) || x.Description.Contains(term)).OrderBy(x => x.Code).Take(100).Select(x => new { x.Code, x.Description }).ToListAsync(ct));
        }).RequireAuthorization("clinical.read");
    }

    private static Guid Actor(ClaimsPrincipal principal) => Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ? actor : throw new ArgumentException("Invalid actor.");
    private static async Task<bool> CanRead(Guid encounterId, ClaimsPrincipal principal, MediCoreDbContext db, CancellationToken ct)
    {
        var actor = Actor(principal);
        var encounter = await db.Encounters.AsNoTracking().Where(x => x.Id == encounterId).Select(x => new { x.DepartmentId, x.DoctorProfileId }).SingleOrDefaultAsync(ct);
        if (encounter is null) return false;
        if (await (from grant in db.UserRoles join role in db.Roles on grant.RoleId equals role.Id where grant.UserId == actor && role.Name == "SuperAdmin" select role.Id).AnyAsync(ct)) return true;
        if (encounter.DoctorProfileId is Guid doctor && await db.DoctorProfiles.AnyAsync(x => x.Id == doctor && db.Employees.Any(e => e.Id == x.EmployeeId && e.UserId == actor && e.IsActive), ct)) return true;
        return await db.Employees.AnyAsync(e => e.DepartmentId == encounter.DepartmentId && e.UserId == actor && e.IsActive && db.UserRoles.Any(ur => ur.UserId == actor && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Nurse")), ct);
    }
    private static async Task AuditRead(MediCoreDbContext db, HttpContext http, ClaimsPrincipal principal, string type, Guid id, CancellationToken ct)
    {
        db.AuditLogs.Add(new AuditLog { ActorId = Actor(principal), Action = "Read", ResourceType = type, ResourceId = id.ToString(), Outcome = "Success", CorrelationId = http.TraceIdentifier });
        await db.SaveChangesAsync(ct);
    }
}
