using System.Collections.Concurrent;
using LoanDesk.Application.Abstractions;
using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<InstalmentDue>,
    IDomainEventHandler<LoanInArrears>,
    IDomainEventHandler<LoanSettled>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(InstalmentDue domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(LoanInArrears domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(LoanSettled domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
