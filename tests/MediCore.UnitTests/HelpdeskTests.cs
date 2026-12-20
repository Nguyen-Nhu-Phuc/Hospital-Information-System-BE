using MediCore.Domain.Helpdesk;
using Xunit;

namespace MediCore.UnitTests;

public sealed class HelpdeskTests
{
    [Fact]
    public void Ticket_requires_assignment_before_work_and_resolution_before_close()
    {
        var ticket = new SupportTicket(Guid.NewGuid(), null, "Workstation", "Printer issue", "Synthetic test issue", TicketPriority.Normal);
        Assert.Throws<InvalidOperationException>(() => ticket.Start());
        ticket.Assign(Guid.NewGuid());
        ticket.Start();
        Assert.Throws<InvalidOperationException>(() => ticket.Close());
        ticket.Resolve("Synthetic fix");
        Assert.NotNull(ticket.ResolvedAt);
        ticket.Close();
        Assert.Equal(TicketStatus.Closed, ticket.Status);
    }
}
