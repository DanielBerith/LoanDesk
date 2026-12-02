using LoanDesk.Application.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.Application.Payments;

public sealed record RecordPaymentRequest(
    DateOnly? PaymentDate,
    decimal? Amount,
    string? Reference,
    OverpaymentOption? OverpaymentOption);

public sealed record PaymentAllocationDto(int InstalmentNumber, decimal Interest, decimal Principal);

public sealed record PaymentDto(
    int Id,
    int LoanId,
    DateOnly PaymentDate,
    decimal Amount,
    string? Reference,
    decimal InterestPaid,
    decimal PrincipalPaid,
    decimal CapitalPrepaid,
    bool IsSettlement,
    OverpaymentOption? OverpaymentOption,
    string RecordedBy,
    DateTimeOffset RecordedAt,
    IReadOnlyList<PaymentAllocationDto> Allocations)
{
    public static PaymentDto From(Payment payment) => new(
        payment.Id,
        payment.LoanId,
        payment.PaymentDate,
        payment.Amount,
        payment.Reference,
        payment.InterestPaid,
        payment.PrincipalPaid,
        payment.CapitalPrepaid,
        payment.IsSettlement,
        payment.OverpaymentOption,
        payment.RecordedBy,
        payment.RecordedAt,
        payment.Allocations
            .OrderBy(a => a.InstalmentNumber)
            .Select(a => new PaymentAllocationDto(a.InstalmentNumber, a.Interest, a.Principal))
            .ToList());
}

/// <summary>The recorded payment and where the loan stands after it.</summary>
public sealed record PaymentReceiptDto(
    PaymentDto Payment,
    LoanStatus LoanStatus,
    decimal InstalmentAmount,
    DateOnly? MaturityDate,
    int InstalmentsRemaining,
    decimal CapitalOutstanding,
    decimal ArrearsAmount);

public sealed record PaymentQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record SettlementQuoteQuery(DateOnly? AsOf = null);

public sealed record SettlementQuoteDto(
    int LoanId,
    DateOnly AsOf,
    decimal InterestDue,
    decimal CapitalDue,
    decimal CapitalNotYetDue,
    decimal AccruedInterest,
    decimal SettlementAmount,
    decimal InterestWaived)
{
    public static SettlementQuoteDto From(int loanId, SettlementQuote quote) => new(
        loanId,
        quote.AsOf,
        quote.InterestDue,
        quote.CapitalDue,
        quote.CapitalNotYetDue,
        quote.AccruedInterest,
        quote.Total,
        quote.InterestWaived);
}

public sealed record StatementQuery(DateOnly? From = null, DateOnly? To = null);

public sealed record LoanStatementDto(
    int LoanId,
    string BorrowerNumber,
    string BorrowerName,
    decimal Principal,
    decimal AnnualInterestRate,
    LoanStatus Status,
    DateOnly From,
    DateOnly To,
    decimal OpeningBalance,
    decimal ClosingBalance,
    StatementTotals Totals,
    IReadOnlyList<StatementLine> Lines);
