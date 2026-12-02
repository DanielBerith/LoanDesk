using System.Globalization;
using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

/// <summary>
/// What was agreed: the amount lent, the yearly interest rate in percent, the number of monthly
/// instalments and the date the money is paid out. Instalments fall due on the same day of each
/// following month, or on the last day of a shorter month.
/// </summary>
public sealed record LoanTerms
{
    public const decimal MaxPrincipal = 10_000_000m;
    public const decimal MaxAnnualInterestRate = 100m;
    public const int InterestRateDecimals = 4;
    public const int MaxTermMonths = 480;

    /// <summary>Keeps every instalment big enough to repay some capital after rounding to cents.</summary>
    public const decimal MinPrincipalPerMonth = 1m;

    private LoanTerms(decimal principal, decimal annualInterestRate, int termMonths, DateOnly startDate)
    {
        Principal = principal;
        AnnualInterestRate = annualInterestRate;
        TermMonths = termMonths;
        StartDate = startDate;
    }

    public decimal Principal { get; }

    /// <summary>Nominal yearly rate in percent, for example 12.5.</summary>
    public decimal AnnualInterestRate { get; }

    public int TermMonths { get; }

    public DateOnly StartDate { get; }

    public decimal MonthlyRate => MonthlyRateFor(AnnualInterestRate);

    /// <summary>The contractual date of the last instalment.</summary>
    public DateOnly MaturityDate => DueDate(TermMonths);

    public static decimal MonthlyRateFor(decimal annualInterestRate) => annualInterestRate / 1200m;

    /// <summary>
    /// The due date of instalment <paramref name="number"/>, always counted from the start date so that
    /// a loan starting on the 31st falls due on the 31st whenever the month has one.
    /// </summary>
    public DateOnly DueDate(int number) => StartDate.AddMonths(number);

    public static LoanTerms Create(decimal principal, decimal annualInterestRate, int termMonths, DateOnly startDate)
    {
        if (principal <= 0m || principal > MaxPrincipal || !Money.HasValidScale(principal))
        {
            throw Invalid($"The principal must be above 0 and at most {Format(MaxPrincipal)}, with at most {Money.Decimals} decimals.");
        }

        if (annualInterestRate < 0m || annualInterestRate > MaxAnnualInterestRate
            || decimal.Round(annualInterestRate, InterestRateDecimals) != annualInterestRate)
        {
            throw Invalid($"The annual interest rate must be between 0 and {Format(MaxAnnualInterestRate)} percent, with at most {InterestRateDecimals} decimals.");
        }

        if (termMonths < 1 || termMonths > MaxTermMonths)
        {
            throw Invalid($"The term must be between 1 and {MaxTermMonths} months.");
        }

        if (principal < MinPrincipalPerMonth * termMonths)
        {
            throw Invalid($"The principal must be at least {Format(MinPrincipalPerMonth)} per month of the term.");
        }

        return new LoanTerms(principal, annualInterestRate, termMonths, startDate);
    }

    /// <summary>Rebuilds terms that were validated when the loan was created.</summary>
    internal static LoanTerms Restore(decimal principal, decimal annualInterestRate, int termMonths, DateOnly startDate) =>
        new(principal, annualInterestRate, termMonths, startDate);

    private static string Format(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static BusinessRuleException Invalid(string message) => new("invalid_loan_terms", message);
}
