using MediCore.Infrastructure;
using MediCore.Domain.Clinical;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MediCore.Api;

public static class IdentitySeed
{
    public static readonly string[] Roles = ["SuperAdmin", "Receptionist", "Doctor", "Nurse", "LabTechnician", "Radiologist", "Pharmacist", "Accountant", "HospitalManager", "ITSupport"];
    private static readonly Dictionary<string, string[]> Matrix = new()
    {
        ["identity.manage"] = ["SuperAdmin"],
        ["organization.read"] = ["SuperAdmin", "HospitalManager", "Receptionist", "Doctor", "Nurse", "Accountant"],
        ["organization.write"] = ["SuperAdmin", "HospitalManager"]
        , ["patients.read"] = ["SuperAdmin", "HospitalManager", "Receptionist", "Doctor", "Nurse"]
        , ["patients.write"] = ["SuperAdmin", "Receptionist"]
        , ["appointments.read"] = ["SuperAdmin", "HospitalManager", "Receptionist", "Doctor"]
        , ["appointments.write"] = ["SuperAdmin", "Receptionist"]
        , ["encounters.read"] = ["SuperAdmin", "Receptionist", "Doctor", "Nurse"]
        , ["encounters.write"] = ["SuperAdmin", "Receptionist"]
        , ["encounters.transition"] = ["SuperAdmin", "Doctor"]
        , ["queue.read"] = ["SuperAdmin", "Receptionist", "Doctor", "Nurse"]
        , ["clinical.read"] = ["Doctor", "Nurse", "SuperAdmin"]
        , ["clinical.vitals.write"] = ["Doctor", "Nurse"]
        , ["clinical.records.write"] = ["Doctor"]
        , ["clinical.sign"] = ["Doctor"]
        , ["pharmacy.read"] = ["SuperAdmin", "Doctor", "Pharmacist", "HospitalManager"]
        , ["pharmacy.catalog.write"] = ["SuperAdmin", "Pharmacist"]
        , ["pharmacy.stock.write"] = ["SuperAdmin", "Pharmacist"]
        , ["pharmacy.prescribe"] = ["Doctor"]
        , ["pharmacy.dispense"] = ["Pharmacist"]
        , ["billing.read"] = ["SuperAdmin", "Accountant", "HospitalManager"]
        , ["billing.write"] = ["SuperAdmin", "Accountant"]
        , ["reports.read"] = ["SuperAdmin", "HospitalManager"]
        , ["reports.export"] = ["SuperAdmin", "HospitalManager"]
        , ["helpdesk.read"] = ["SuperAdmin", "ITSupport", "HospitalManager", "Receptionist", "Doctor", "Nurse", "LabTechnician", "Radiologist", "Pharmacist", "Accountant"]
        , ["helpdesk.create"] = ["SuperAdmin", "ITSupport", "HospitalManager", "Receptionist", "Doctor", "Nurse", "LabTechnician", "Radiologist", "Pharmacist", "Accountant"]
        , ["helpdesk.manage"] = ["ITSupport"]
        , ["audit.read"] = ["SuperAdmin"]
        , ["lab.read"] = ["SuperAdmin", "Doctor", "LabTechnician"]
        , ["lab.catalog.write"] = ["SuperAdmin"]
        , ["lab.order"] = ["Doctor"]
        , ["lab.process"] = ["LabTechnician"]
        , ["lab.verify"] = ["LabTechnician"]
        , ["radiology.read"] = ["SuperAdmin", "Doctor", "Radiologist"]
        , ["radiology.catalog.write"] = ["SuperAdmin"]
        , ["radiology.order"] = ["Doctor"]
        , ["radiology.process"] = ["Radiologist"]
        , ["radiology.verify"] = ["Radiologist"]
        , ["notifications.read"] = Roles
    };

    public static async Task RunAsync(IServiceProvider services, IConfiguration config)
    {
        using var scope = services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var name in Roles)
        {
            if (!await roles.RoleExistsAsync(name))
            {
                var created = await roles.CreateAsync(new IdentityRole<Guid>(name));
                if (!created.Succeeded) throw new InvalidOperationException($"Could not seed role {name}.");
            }
        }
        var db = scope.ServiceProvider.GetRequiredService<MediCoreDbContext>();
        foreach (var (code, allowedRoles) in Matrix)
        {
            var permission = await db.Permissions.SingleOrDefaultAsync(x => x.Code == code);
            if (permission is null)
            {
                permission = new Permission { Code = code };
                db.Permissions.Add(permission);
                await db.SaveChangesAsync();
            }
            foreach (var roleName in allowedRoles)
            {
                var role = await roles.FindByNameAsync(roleName) ?? throw new InvalidOperationException($"Missing role {roleName}.");
                if (!await db.RolePermissions.AnyAsync(x => x.RoleId == role.Id && x.PermissionId == permission.Id))
                    db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id });
            }
        }
        await db.SaveChangesAsync();
        foreach (var (code, description) in new[] { ("Z00.0", "General medical examination example"), ("R50.9", "Fever example") })
        {
            if (!await db.Icd10Codes.AnyAsync(x => x.Code == code)) db.Icd10Codes.Add(new Icd10Code(code, description));
        }
        await db.SaveChangesAsync();
        var email = config["Bootstrap:AdminEmail"];
        var password = config["Bootstrap:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(password)) return;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) throw new InvalidOperationException("Both Bootstrap:AdminEmail and Bootstrap:AdminPassword are required.");
        var users = scope.ServiceProvider.GetRequiredService<UserManager<StaffUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new StaffUser { UserName = email, Email = email, EmailConfirmed = true, LockoutEnabled = true };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded) throw new InvalidOperationException("Bootstrap administrator does not meet password requirements or could not be created.");
        }
        else if (!await users.IsInRoleAsync(user, "SuperAdmin")) throw new InvalidOperationException("Bootstrap email belongs to an existing non-admin account.");
        if (!await users.IsInRoleAsync(user, "SuperAdmin"))
        {
            var assigned = await users.AddToRoleAsync(user, "SuperAdmin");
            if (!assigned.Succeeded) throw new InvalidOperationException("Could not assign bootstrap administrator role.");
        }
    }
}
