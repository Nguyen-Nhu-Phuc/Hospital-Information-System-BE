using MediCore.Domain.Notifications;
using MediCore.Domain.Radiology;
using Xunit;

namespace MediCore.UnitTests;

public sealed class RadiologyNotificationTests
{
    [Fact]
    public void Imaging_order_requires_schedule_and_ordered_transitions()
    {
        var order = new ImagingOrder(Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => order.MoveTo(ImagingStatus.InProgress));
        order.Schedule(DateTimeOffset.UtcNow.AddMinutes(10));
        order.MoveTo(ImagingStatus.InProgress);
        order.MoveTo(ImagingStatus.ResultEntered);
        order.MoveTo(ImagingStatus.Verified);
        order.MoveTo(ImagingStatus.Completed);
        Assert.NotNull(order.CompletedAt);
    }

    [Fact]
    public void Verified_imaging_report_requires_separate_verifier_and_preserves_original()
    {
        var author = Guid.NewGuid();
        var report = new ImagingReport(Guid.NewGuid(), "Original findings", "Original conclusion", author);
        Assert.Throws<InvalidOperationException>(() => report.Verify(author));
        report.Verify(Guid.NewGuid());
        var amendment = new ImagingReportAmendment(report.Id, 2, "Corrected findings", "Corrected conclusion", "Transcription", Guid.NewGuid());
        Assert.Equal("Original findings", report.Findings);
        Assert.Equal(2, amendment.VersionNumber);
    }

    [Fact]
    public void Attachment_rejects_path_traversal_and_mismatched_signature()
    {
        var order = Guid.NewGuid(); var actor = Guid.NewGuid();
        var pdf = "%PDF-1.4\nSynthetic"u8.ToArray();
        Assert.Throws<ArgumentException>(() => new ImagingAttachment(order, "../report.pdf", "application/pdf", pdf, actor));
        Assert.Throws<ArgumentException>(() => new ImagingAttachment(order, "report.png", "image/png", pdf, actor));
        Assert.Throws<ArgumentException>(() => new ImagingAttachment(order, "report.exe", "application/pdf", pdf, actor));
    }

    [Fact]
    public void Notification_read_state_is_idempotent()
    {
        var notification = new UserNotification(Guid.NewGuid(), "LabResultVerified", "LabOrder", Guid.NewGuid());
        Assert.Null(notification.ReadAt);
        notification.MarkRead();
        var first = notification.ReadAt;
        notification.MarkRead();
        Assert.Equal(first, notification.ReadAt);
    }
}
