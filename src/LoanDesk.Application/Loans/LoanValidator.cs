using LoanDesk.Application.Common;
using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.Application.Loans;

public static class LoanValidator
{
    /// <summary>How far ahead a loan's start date may be set.</summary>
    public const int MaxDaysAheadForStartDate = 366;

    public static ValidationResult Validate(CreateLoanRequest request, DateOnly today) => new ValidationBuilder()
        .Id(request.BorrowerId, "borrowerId")
        .Terms(request.Principal, request.AnnualInterestRate, request.TermMonths, request.StartDate, today)
        .Optional(request.Purpose, "purpose", Loan.PurposeMaxLength)
        .Build();

    public static ValidationResult Validate(UpdateLoanRequest request, DateOnly today) => new ValidationBuilder()
        .Terms(request.Principal, request.AnnualInterestRate, request.TermMonths, request.StartDate, today)
        .Optional(request.Purpose, "purpose", Loan.PurposeMaxLength)
        .Build();

    public static ValidationResult Validate(SchedulePreviewQuery query, DateOnly today) => new ValidationBuilder()
        .Terms(query.Principal, query.AnnualInterestRate, query.TermMonths, query.StartDate, today)
        .Build();

    public static ValidationResult Validate(CancelLoanRequest request) => new ValidationBuilder()
        .Required(request.Reason, "reason", Loan.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(LoanQuery query) => new ValidationBuilder()
        .Id(query.BorrowerId, "borrowerId", required: false)
        .Defined(query.Status, "status")
        .DateRange(query.StartedFrom, query.StartedTo, "startedTo", "startedFrom")
        .Decimal(query.MinPrincipal, "minPrincipal", 0m, LoanTerms.MaxPrincipal, Money.Decimals, allowMinimum: true)
        .Decimal(query.MaxPrincipal, "maxPrincipal", 0m, LoanTerms.MaxPrincipal, Money.Decimals, allowMinimum: true)
        .Must(query.MinPrincipal is null || query.MaxPrincipal is null || query.MinPrincipal <= query.MaxPrincipal, "maxPrincipal", "Must be at least minPrincipal.")
        .Paging(query)
        .Build();

    private static ValidationBuilder Terms(
        this ValidationBuilder builder,
        decimal? principal,
        decimal? annualInterestRate,
        int? termMonths,
        DateOnly? startDate,
        DateOnly today)
    {
        var latestStart = today.AddDays(MaxDaysAheadForStartDate);
        return builder
            .Required(principal, "principal")
            .Decimal(principal, "principal", 0m, LoanTerms.MaxPrincipal, Money.Decimals)
            .Required(annualInterestRate, "annualInterestRate")
            .Decimal(annualInterestRate, "annualInterestRate", 0m, LoanTerms.MaxAnnualInterestRate, LoanTerms.InterestRateDecimals, allowMinimum: true)
            .Required(termMonths, "termMonths")
            .Range(termMonths, "termMonths", 1, LoanTerms.MaxTermMonths)
            .Must(
                principal is null || termMonths is not (>= 1 and <= LoanTerms.MaxTermMonths) || principal >= LoanTerms.MinPrincipalPerMonth * termMonths,
                "principal",
                "Must be at least 1.00 per month of the term.")
            .Required(startDate, "startDate")
            .Date(startDate, "startDate")
            .Must(startDate is null || startDate <= latestStart, "startDate", $"Must be on or before {latestStart:yyyy-MM-dd}.");
    }
}
