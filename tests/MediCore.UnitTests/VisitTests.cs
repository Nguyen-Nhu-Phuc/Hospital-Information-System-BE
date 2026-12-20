using MediCore.Domain.Visits;
using Xunit;

namespace MediCore.UnitTests;

public sealed class VisitTests
{
    [Fact]
    public void Patient_rejects_future_birth_date()
    {
        Assert.Throws<ArgumentException>(() => new Patient("Synthetic Person", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)), PatientSex.Unknown, null, null));
    }

    [Fact]
    public void Appointment_rejects_duplicate_check_in_and_invalid_cancellation()
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(30);
        var appointment = new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), start, start.AddMinutes(30));
        appointment.CheckIn();
        Assert.Equal(AppointmentStatus.CheckedIn, appointment.Status);
        Assert.Throws<InvalidOperationException>(appointment.CheckIn);
        Assert.Throws<InvalidOperationException>(appointment.Cancel);
    }

    [Fact]
    public void Appointment_rejects_early_check_in()
    {
        var start = DateTimeOffset.UtcNow.AddDays(1);
        var appointment = new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), start, start.AddMinutes(30));
        Assert.Throws<InvalidOperationException>(appointment.CheckIn);
    }

    [Fact]
    public void Appointment_reschedules_only_while_scheduled()
    {
        var start = DateTimeOffset.UtcNow.AddMinutes(30);
        var appointment = new Appointment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), start, start.AddMinutes(30));
        appointment.Reschedule(start.AddHours(1), start.AddHours(2));
        Assert.Equal(start.AddHours(1), appointment.StartsAt);
        appointment.Cancel();
        Assert.Throws<InvalidOperationException>(() => appointment.Reschedule(start.AddHours(3), start.AddHours(4)));
    }

    [Fact]
    public void Encounter_requires_valid_transitions()
    {
        var encounter = new Encounter(Guid.NewGuid(), Guid.NewGuid(), null, null);
        Assert.Throws<InvalidOperationException>(() => encounter.MoveTo(EncounterStatus.Completed));
        encounter.MoveTo(EncounterStatus.Waiting);
        encounter.MoveTo(EncounterStatus.InProgress);
        encounter.MoveTo(EncounterStatus.ReadyForDischarge);
        encounter.MoveTo(EncounterStatus.Completed);
        Assert.Throws<InvalidOperationException>(() => encounter.MoveTo(EncounterStatus.Cancelled));
    }
}
