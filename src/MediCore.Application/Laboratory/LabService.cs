using MediCore.Contracts;
using MediCore.Domain.Laboratory;
using MediCore.Domain.Visits;

namespace MediCore.Application.Laboratory;

public interface ILabStore
{
    Task<Encounter?> EncounterAsync(Guid id, CancellationToken ct);
    Task<bool> DoctorAssignedAsync(Guid encounterId, Guid actorId, CancellationToken ct);
    Task<bool> LabStaffForOrderAsync(Guid orderId, Guid actorId, CancellationToken ct);
    Task<LabTest?> TestAsync(Guid id, CancellationToken ct);
    Task<bool> BillingServiceActiveAsync(Guid id, CancellationToken ct);
    Task<LabOrder?> OrderAsync(Guid id, CancellationToken ct);
    Task<LabOrderItem?> ItemAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<LabOrderItem>> ItemsAsync(Guid orderId, CancellationToken ct);
    Task<int> LatestAmendmentVersionAsync(Guid itemId, CancellationToken ct);
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> action, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    Task SaveAsync(CancellationToken ct);
}

public sealed class LabService(ILabStore store)
{
    public async Task<Guid> CreateTestAsync(LabTestCreateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BillingServiceId is Guid billingId && !await store.BillingServiceActiveAsync(billingId, ct)) throw new NotFoundException("Active billing service not found.");
        var test = new LabTest(request.Code, request.Name, request.Category, request.Unit, request.ReferenceText, request.BillingServiceId);
        store.Add(test); await store.SaveAsync(ct); return test.Id;
    }
    public async Task<Guid> OrderAsync(LabOrderCreateRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TestIds is null || request.TestIds.Count is < 1 or > 50 || request.TestIds.Distinct().Count() != request.TestIds.Count) throw new ArgumentException("One to 50 distinct tests are required.");
        var encounter = await store.EncounterAsync(request.EncounterId, ct) ?? throw new NotFoundException("Encounter not found.");
        if (encounter.Status != EncounterStatus.InProgress || !await store.DoctorAssignedAsync(encounter.Id, actorId, ct)) throw new ForbiddenException("Assigned doctor with active encounter required.");
        var order = new LabOrder(encounter.Id, actorId);
        foreach (var id in request.TestIds)
        {
            if (await store.TestAsync(id, ct) is not { IsActive: true }) throw new NotFoundException("Active laboratory test not found.");
            store.Add(new LabOrderItem(order.Id, id));
        }
        store.Add(order); await store.SaveAsync(ct); return order.Id;
    }
    public Task CollectAsync(Guid orderId, Guid itemId, string sampleIdentifier, Guid actorId, CancellationToken ct) => store.InSerializableTransactionAsync(async () =>
    {
        await RequireLabStaff(orderId, actorId, ct);
        var order = await store.OrderAsync(orderId, ct) ?? throw new NotFoundException("Laboratory order not found.");
        if (order.Status is not (LabOrderStatus.Ordered or LabOrderStatus.SampleCollected)) throw new ConflictException("Order does not accept samples.");
        var item = await GetItem(orderId, itemId, ct);
        item.Collect(sampleIdentifier, actorId);
        if (order.Status == LabOrderStatus.Ordered && (await store.ItemsAsync(orderId, ct)).All(x => x.CollectedAt is not null)) order.MoveTo(LabOrderStatus.SampleCollected);
        await store.SaveAsync(ct); return true;
    }, ct);
    public async Task StartProcessingAsync(Guid orderId, Guid actorId, CancellationToken ct)
    {
        await RequireLabStaff(orderId, actorId, ct);
        var order = await store.OrderAsync(orderId, ct) ?? throw new NotFoundException("Laboratory order not found.");
        order.MoveTo(LabOrderStatus.Processing); await store.SaveAsync(ct);
    }
    public Task EnterResultAsync(Guid orderId, Guid itemId, string value, Guid actorId, CancellationToken ct) => store.InSerializableTransactionAsync(async () =>
    {
        await RequireLabStaff(orderId, actorId, ct);
        var order = await store.OrderAsync(orderId, ct) ?? throw new NotFoundException("Laboratory order not found.");
        if (order.Status is not (LabOrderStatus.Processing or LabOrderStatus.ResultEntered)) throw new ConflictException("Order is not processing.");
        var item = await GetItem(orderId, itemId, ct);
        var test = await store.TestAsync(item.LabTestId, ct) ?? throw new NotFoundException("Laboratory test not found.");
        item.EnterResult(value, test.Unit, test.ReferenceText, actorId);
        if (order.Status == LabOrderStatus.Processing && (await store.ItemsAsync(orderId, ct)).All(x => x.EnteredAt is not null)) order.MoveTo(LabOrderStatus.ResultEntered);
        await store.SaveAsync(ct); return true;
    }, ct);
    public Task VerifyAsync(Guid orderId, Guid itemId, Guid actorId, CancellationToken ct) => store.InSerializableTransactionAsync(async () =>
    {
        await RequireLabStaff(orderId, actorId, ct);
        var order = await store.OrderAsync(orderId, ct) ?? throw new NotFoundException("Laboratory order not found.");
        if (order.Status is not (LabOrderStatus.ResultEntered or LabOrderStatus.Verified)) throw new ConflictException("Order has no results ready for verification.");
        var item = await GetItem(orderId, itemId, ct);
        item.Verify(actorId);
        if (order.Status == LabOrderStatus.ResultEntered && (await store.ItemsAsync(orderId, ct)).All(x => x.VerifiedAt is not null)) order.MoveTo(LabOrderStatus.Verified);
        await store.SaveAsync(ct); return true;
    }, ct);
    public async Task CompleteAsync(Guid orderId, Guid actorId, CancellationToken ct)
    {
        await RequireLabStaff(orderId, actorId, ct);
        var order = await store.OrderAsync(orderId, ct) ?? throw new NotFoundException("Laboratory order not found.");
        order.MoveTo(LabOrderStatus.Completed); await store.SaveAsync(ct);
    }
    public Task<int> AmendAsync(Guid orderId, Guid itemId, LabAmendmentRequest request, Guid actorId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return store.InSerializableTransactionAsync(async () =>
        {
            await RequireLabStaff(orderId, actorId, ct);
            var order = await store.OrderAsync(orderId, ct) ?? throw new NotFoundException("Laboratory order not found.");
            if (order.Status is not (LabOrderStatus.Verified or LabOrderStatus.Completed)) throw new ConflictException("Only verified results may be amended.");
            var item = await GetItem(orderId, itemId, ct);
            if (item.VerifiedAt is null || item.ResultValue is null) throw new ConflictException("Verified result required.");
            var version = Math.Max(1, await store.LatestAmendmentVersionAsync(itemId, ct)) + 1;
            store.Add(new LabResultAmendment(itemId, version, item.ResultValue, request.Value, request.Reason, actorId));
            await store.SaveAsync(ct); return version;
        }, ct);
    }
    private async Task<LabOrderItem> GetItem(Guid orderId, Guid itemId, CancellationToken ct)
    {
        var item = await store.ItemAsync(itemId, ct);
        return item is not null && item.LabOrderId == orderId ? item : throw new NotFoundException("Laboratory order item not found.");
    }
    private async Task RequireLabStaff(Guid orderId, Guid actorId, CancellationToken ct)
    {
        if (!await store.LabStaffForOrderAsync(orderId, actorId, ct)) throw new ForbiddenException("Active laboratory staff required.");
    }
}
