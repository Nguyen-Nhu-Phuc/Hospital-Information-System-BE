namespace MediCore.Application;

public interface IAuditContext
{
    Guid? ActorId { get; }
    string CorrelationId { get; }
}
