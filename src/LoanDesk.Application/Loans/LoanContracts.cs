using LoanDesk.Application.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.Application.Loans;

public sealed record LoanSummaryDto(
    int Id,
    int BorrowerId,
    string BorrowerNumber,
    string BorrowerName,
    decimal Principal,
    decimal AnnualInterestRate,
    int TermMonths,
    DateOnly StartDate,
    LoanStatus Status,
    decimal InstalmentAmount,
    DateOnly? MaturityDate,
    decimal CapitalOutstanding,
    DateOnly? ArrearsSince);

/// <summary>Where an active or settled loan stands today.</summary>
public sealed record LoanBalanceDto(
    DateOnly AsOf,
    decimal TotalPaid,
    decimal InterestPaid,
    decimal CapitalPaid,
    decimal CapitalOutstanding,
    decimal ArrearsAmount,
    int DaysInArrears,
    int InstalmentsInArrears,
    int InstalmentsPaid,
    int InstalmentsRemaining,
    DateOnly? NextDueDate,
    decimal? NextAmountDue,
    DateOnly? LastPaymentDate);

public sealed record LoanDto(
    int Id,
    int BorrowerId,
    string BorrowerNumber,
    string BorrowerName,
    decimal Principal,
    decimal AnnualInterestRate,
    int TermMonths,
    DateOnly StartDate,
    string? Purpose,
    LoanStatus Status,
    IReadOnlyList<LoanStatus> AllowedTransitions,
    decimal InstalmentAmount,
    DateOnly? MaturityDate,
    LoanBalanceDto? Balance,
    DateOnly? ArrearsSince,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    string? ActivatedBy,
    DateTimeOffset? ActivatedAt,
    DateOnly? SettledOn,
    string? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancellationReason);

public sealed record CreateLoanRequest(
    int? BorrowerId,
    decimal? Principal,
    decimal? AnnualInterestRate,
    int? TermMonths,
    DateOnly? StartDate,
    string? Purpose);

public sealed record UpdateLoanRequest(
    decimal? Principal,
    decimal? AnnualInterestRate,
    int? TermMonths,
    DateOnly? StartDate,
    string? Purpose);

public sealed record CancelLoanRequest(string? Reason);

public sealed record LoanQuery(
    int? BorrowerId = null,
    LoanStatus? Status = null,
    bool? InArrears = null,
    DateOnly? StartedFrom = null,
    DateOnly? StartedTo = null,
    decimal? MinPrincipal = null,
    decimal? MaxPrincipal = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record SchedulePreviewQuery(
    decimal? Principal = null,
    decimal? AnnualInterestRate = null,
    int? TermMonths = null,
    DateOnly? StartDate = null);

public sealed record InstalmentDto(
    int Number,
    DateOnly DueDate,
    decimal Principal,
    decimal Interest,
    decimal Total,
    decimal PrincipalPaid,
    decimal InterestPaid,
    decimal Outstanding,
    DateOnly? PaidOn,
    InstalmentState State);

public sealed record ScheduleDto(
    int? LoanId,
    decimal Principal,
    decimal AnnualInterestRate,
    int TermMonths,
    DateOnly StartDate,
    decimal InstalmentAmount,
    decimal TotalInterest,
    decimal TotalRepayable,
    DateOnly? MaturityDate,
    IReadOnlyList<InstalmentDto> Instalments);
