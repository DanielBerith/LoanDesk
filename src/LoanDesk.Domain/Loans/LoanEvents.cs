using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

/// <summary>An instalment has reached its due date and is not fully paid.</summary>
public sealed record InstalmentDue(
    int LoanId,
    int BorrowerId,
    int InstalmentNumber,
    DateOnly DueDate,
    decimal AmountDue,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A loan has an instalment that was not paid by its due date, and was not in arrears before.</summary>
public sealed record LoanInArrears(
    int LoanId,
    int BorrowerId,
    decimal ArrearsAmount,
    DateOnly OldestDueDate,
    int DaysInArrears,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>A loan has been repaid in full, at maturity or early.</summary>
public sealed record LoanSettled(
    int LoanId,
    int BorrowerId,
    DateOnly SettledOn,
    bool Early,
    decimal TotalPaid,
    decimal InterestPaid,
    DateTimeOffset OccurredAt) : IDomainEvent;
