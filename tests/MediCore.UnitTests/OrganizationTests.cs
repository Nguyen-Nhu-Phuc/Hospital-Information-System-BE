using MediCore.Domain.Organization;
using Xunit;

namespace MediCore.UnitTests;

public sealed class OrganizationTests
{
    [Fact]
    public void Department_normalizes_code_and_rejects_blank_name()
    {
        var department = new Department(" card ", "Cardiology");
        Assert.Equal("CARD", department.Code);
        Assert.Throws<ArgumentException>(() => department.Update("CARD", "  ", true));
    }

    [Fact]
    public void Service_price_rejects_negative_and_reversed_period()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentException>(() => new ServicePrice(Guid.NewGuid(), -1, now, null));
        Assert.Throws<ArgumentException>(() => new ServicePrice(Guid.NewGuid(), 100, now, now.AddDays(-1)));
    }

    [Fact]
    public void Doctor_profile_requires_license_and_specialty()
    {
        Assert.Throws<ArgumentException>(() => new DoctorProfile(Guid.NewGuid(), " ", "Cardiology"));
        Assert.Throws<ArgumentException>(() => new DoctorProfile(Guid.NewGuid(), "VN-123", " "));
        var doctor = new DoctorProfile(Guid.NewGuid(), " vn-123 ", "Cardiology");
        Assert.Equal("VN-123", doctor.LicenseNumber);
    }
}
