using MediCore.Domain.Laboratory;
using Xunit;

namespace MediCore.UnitTests;

public sealed class LaboratoryTests
{
    [Fact]
    public void Order_rejects_skipped_transitions()
    {
        var order = new LabOrder(Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => order.MoveTo(LabOrderStatus.Verified));
        order.MoveTo(LabOrderStatus.SampleCollected);
        order.MoveTo(LabOrderStatus.Processing);
        order.MoveTo(LabOrderStatus.ResultEntered);
        order.MoveTo(LabOrderStatus.Verified);
        order.MoveTo(LabOrderStatus.Completed);
        Assert.NotNull(order.CompletedAt);
    }

    [Fact]
    public void Verified_result_is_immutable_and_needs_independent_verifier()
    {
        var item = new LabOrderItem(Guid.NewGuid(), Guid.NewGuid());
        var author = Guid.NewGuid();
        item.Collect("SYN-001", author);
        item.EnterResult("Synthetic result", "unit", "reference", author);
        Assert.Throws<InvalidOperationException>(() => item.Verify(author));
        item.Verify(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => item.EnterResult("Changed", "unit", "reference", author));
        var amendment = new LabResultAmendment(item.Id, 2, "Synthetic result", "Corrected", "Transcription correction", Guid.NewGuid());
        Assert.Equal("Synthetic result", item.ResultValue);
        Assert.Equal(2, amendment.VersionNumber);
    }
}
