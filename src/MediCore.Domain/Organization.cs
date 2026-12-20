namespace MediCore.Domain.Organization;

public sealed class Department
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    public byte[] RowVersion { get; private set; } = [];
    private Department() { }
    public Department(string code, string name) { Update(code, name, true); }
    public void Update(string code, string name, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 20) throw new ArgumentException("Department code is required and must be at most 20 characters.");
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200) throw new ArgumentException("Department name is required and must be at most 200 characters.");
        Code = code.Trim().ToUpperInvariant(); Name = name.Trim(); IsActive = isActive;
    }
}

public sealed class Employee
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid DepartmentId { get; private set; }
    public Guid? UserId { get; private set; }
    public string Code { get; private set; } = "";
    public string FullName { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    private Employee() { }
    public Employee(Guid departmentId, string code, string fullName, Guid? userId)
    {
        Update(departmentId, code, fullName, userId, true);
    }
    public void Update(Guid departmentId, string code, string fullName, Guid? userId, bool isActive)
    {
        if (departmentId == Guid.Empty || string.IsNullOrWhiteSpace(code) || code.Length > 20 || string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200) throw new ArgumentException("Valid department, code and name are required.");
        DepartmentId = departmentId; Code = code.Trim().ToUpperInvariant(); FullName = fullName.Trim(); UserId = userId; IsActive = isActive;
    }
}

public sealed class Service
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public bool IsActive { get; private set; } = true;
    private Service() { }
    public Service(string code, string name)
    {
        Update(code, name, true);
    }
    public void Update(string code, string name, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 20 || string.IsNullOrWhiteSpace(name) || name.Length > 200) throw new ArgumentException("Valid service code and name are required.");
        Code = code.Trim().ToUpperInvariant(); Name = name.Trim(); IsActive = isActive;
    }
}

public sealed class ServicePrice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ServiceId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTimeOffset EffectiveFrom { get; private set; }
    public DateTimeOffset? EffectiveTo { get; private set; }
    private ServicePrice() { }
    public ServicePrice(Guid serviceId, decimal amount, DateTimeOffset effectiveFrom, DateTimeOffset? effectiveTo)
    {
        if (serviceId == Guid.Empty || amount < 0 || amount != decimal.Round(amount, 2) || effectiveTo <= effectiveFrom) throw new ArgumentException("Invalid price or effective period.");
        ServiceId = serviceId; Amount = amount; EffectiveFrom = effectiveFrom.ToUniversalTime(); EffectiveTo = effectiveTo?.ToUniversalTime();
    }
}

public sealed class DoctorProfile
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EmployeeId { get; private set; }
    public string LicenseNumber { get; private set; } = "";
    public string Specialty { get; private set; } = "";
    private DoctorProfile() { }
    public DoctorProfile(Guid employeeId, string licenseNumber, string specialty)
    {
        EmployeeId = employeeId; Update(licenseNumber, specialty);
    }
    public void Update(string licenseNumber, string specialty)
    {
        if (EmployeeId == Guid.Empty || string.IsNullOrWhiteSpace(licenseNumber) || licenseNumber.Length > 50 || string.IsNullOrWhiteSpace(specialty) || specialty.Length > 200) throw new ArgumentException("Employee, license number and specialty are required.");
        LicenseNumber = licenseNumber.Trim().ToUpperInvariant(); Specialty = specialty.Trim();
    }
}
