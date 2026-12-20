namespace MediCore.Contracts;

public sealed record MedicineCreateRequest(string Code, string Name, string Unit, string Category, int ReorderLevel);
public sealed record MedicinePriceRequest(decimal Amount, DateTimeOffset EffectiveFrom, DateTimeOffset? EffectiveTo);
public sealed record BatchCreateRequest(Guid MedicineId, string BatchNumber, DateOnly ExpiresOn);
public sealed record StockChangeRequest(int Quantity, string Reference);
public sealed record PrescriptionItemInput(Guid MedicineId, string Dose, string Route, string Frequency, int DurationDays, int Quantity);
public sealed record PrescriptionCreateRequest(Guid EncounterId, IReadOnlyList<PrescriptionItemInput> Items);
public sealed record DispenseRequest(Guid ItemId, int Quantity, string IdempotencyKey);
public sealed record DispenseReversalRequest(string Reason);
public sealed record PrescriptionCancelRequest(string Reason, string IdempotencyKey);
public sealed record PrescriptionAmendRequest(int Quantity, string Reason, string IdempotencyKey);
