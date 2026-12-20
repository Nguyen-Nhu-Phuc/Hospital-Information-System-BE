using MediCore.Contracts;
using MediCore.Domain.Radiology;
using MediCore.Domain.Visits;

namespace MediCore.Application.Radiology;

public interface IRadiologyStore
{
    Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct);
    Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct);
    Task<bool> RadiologistForOrderAsync(Guid orderId, Guid actorId, CancellationToken ct);
    Task<ImagingService?> ServiceAsync(Guid id, CancellationToken ct);
    Task<bool> BillingServiceActiveAsync(Guid id, CancellationToken ct);
    Task<ImagingOrder?> OrderAsync(Guid id, CancellationToken ct);
    Task<ImagingReport?> ReportAsync(Guid orderId, CancellationToken ct);
    Task<int> LatestVersionAsync(Guid reportId, CancellationToken ct);
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class RadiologyService(IRadiologyStore store)
{
    public async Task<Guid> CreateServiceAsync(ImagingServiceCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BillingServiceId is Guid billingId && !await store.BillingServiceActiveAsync(billingId, ct)) throw new NotFoundException("Active billing service not found.");
        var service = new ImagingService(request.Code, request.Name, request.Category, request.BillingServiceId);
        store.Add(service); await store.SaveAsync(ct); return service.Id;
    }
    public async Task<Guid> OrderAsync(ImagingOrderCreateRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ServiceIds is null || request.ServiceIds.Count is < 1 or > 20 || request.ServiceIds.Distinct().Count() != request.ServiceIds.Count) throw new ArgumentException("One to 20 distinct imaging services are required.");
        var encounter = await store.EncounterAsync(request.EncounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status != EncounterStatus.InProgress || !await store.DoctorAssignedAsync(encounter.Id, actorId, ct)) throw new ForbiddenException("Assigned doctor with active encounter required.");
        var order = new ImagingOrder(encounter.Id, actorId);
        foreach (var id in request.ServiceIds)
        {
            if (await store.ServiceAsync(id, ct) is not { IsActive: true }) throw new NotFoundException("Active imaging service not found.");
            store.Add(new ImagingOrderItem(order.Id, id));
        }
        store.Add(order); await store.SaveAsync(ct); return order.Id;
    }
    public async Task ScheduleAsync(Guid id, DateTimeOffset scheduledAt, Guid actorId, CancellationToken ct)
    {
        await RequireRadiologist(id, actorId, ct);
        var order = await store.OrderAsync(id, ct) ?? throw new NotFoundException("Imaging order not found.");
        order.Schedule(scheduledAt); await store.SaveAsync(ct);
    }
    public async Task StartAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        await RequireRadiologist(id, actorId, ct);
        var order = await store.OrderAsync(id, ct) ?? throw new NotFoundException("Imaging order not found.");
        order.MoveTo(ImagingStatus.InProgress); await store.SaveAsync(ct);
    }
    public async Task<Guid> EnterReportAsync(Guid id, ImagingReportRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RequireRadiologist(id, actorId, ct);
        var order = await store.OrderAsync(id, ct) ?? throw new NotFoundException("Imaging order not found.");
        if (order.Status != ImagingStatus.InProgress || await store.ReportAsync(id, ct) is not null) throw new ConflictException("Imaging order is not ready for a new report.");
        var report = new ImagingReport(id, request.Findings, request.Conclusion, actorId);
        order.MoveTo(ImagingStatus.ResultEntered);
        store.Add(report); await store.SaveAsync(ct); return report.Id;
    }
    public async Task VerifyAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        await RequireRadiologist(id, actorId, ct);
        var order = await store.OrderAsync(id, ct) ?? throw new NotFoundException("Imaging order not found.");
        if (order.Status != ImagingStatus.ResultEntered) throw new ConflictException("Imaging report is not ready for verification.");
        var report = await store.ReportAsync(id, ct) ?? throw new NotFoundException("Imaging report not found.");
        report.Verify(actorId); order.MoveTo(ImagingStatus.Verified); await store.SaveAsync(ct);
    }
    public async Task CompleteAsync(Guid id, Guid actorId, CancellationToken ct)
    {
        await RequireRadiologist(id, actorId, ct);
        var order = await store.OrderAsync(id, ct) ?? throw new NotFoundException("Imaging order not found.");
        order.MoveTo(ImagingStatus.Completed); await store.SaveAsync(ct);
    }
    public Task<int> AmendAsync(Guid id, ImagingAmendmentRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            await RequireRadiologist(id, actorId, ct);
            var order = await store.OrderAsync(id, ct) ?? throw new NotFoundException("Imaging order not found.");
            if (order.Status is not (ImagingStatus.Verified or ImagingStatus.Completed)) throw new ConflictException("Verified report required for amendment.");
            var report = await store.ReportAsync(id, ct) ?? throw new NotFoundException("Imaging report not found.");
            var version = Math.Max(1, await store.LatestVersionAsync(report.Id, ct)) + 1;
            store.Add(new ImagingReportAmendment(report.Id, version, request.Findings, request.Conclusion, request.Reason, actorId));
            await store.SaveAsync(ct); return version;
        }, ct);
    }
    public async Task<Guid> UploadAsync(Guid id, ImagingAttachmentRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RequireRadiologist(id, actorId, ct);
        if (await store.OrderAsync(id, ct) is not { Status: ImagingStatus.InProgress or ImagingStatus.ResultEntered or ImagingStatus.Verified }) throw new ConflictException("Imaging order is not accepting attachments.");
        if (string.IsNullOrWhiteSpace(request.Base64Content) || request.Base64Content.Length > 6_700_000) throw new ArgumentException("Attachment is missing or too large.");
        byte[] data;
        try { data = Convert.FromBase64String(request.Base64Content); }
        catch (FormatException) { throw new ArgumentException("Attachment content is not valid Base64."); }
        var attachment = new ImagingAttachment(id, request.FileName, request.ContentType, data, actorId);
        store.Add(attachment); await store.SaveAsync(ct); return attachment.Id;
    }
    private async Task RequireRadiologist(Guid orderId, Guid actorId, CancellationToken ct)
    {
        if (!await store.RadiologistForOrderAsync(orderId, actorId, ct)) throw new ForbiddenException("Active radiologist required.");
    }
}
