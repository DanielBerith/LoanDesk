namespace LoanDesk.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
