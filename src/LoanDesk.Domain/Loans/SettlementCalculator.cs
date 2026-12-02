using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

/// <summary>What it costs to repay a loan in full on a given date.</summary>
/// <remarks>"Due" covers every instalment due on or before <see cref="AsOf"/>, including one due that day.</remarks>
public sealed record SettlementQuote(
    DateOnly AsOf,
    decimal InterestDue,
    decimal CapitalDue,
    decimal CapitalNotYetDue,
    decimal AccruedInterest,
    decimal InterestWaived,
    int? CurrentInstalmentNumber)
{
    public decimal AmountDue => InterestDue + CapitalDue;

    /// <summary>The capital not yet due plus the interest earned on it so far this month.</summary>
    public decimal AmountNotYetDue => CapitalNotYetDue + AccruedInterest;

    public decimal Total => AmountDue + AmountNotYetDue;
}

/// <summary>
/// Works out an early settlement: everything already due and unpaid, all the capital not yet due, and
/// the interest of the current month only for the days that have passed. Interest of later months is
/// waived.
/// </summary>
public static class SettlementCalculator
{
    public static SettlementQuote Quote(IReadOnlyCollection<InstalmentPosition> instalments, DateOnly loanStart, DateOnly asOf)
    {
        var ordered = instalments.OrderBy(i => i.Number).ToList();
        var due = ordered.Where(i => i.DueDate <= asOf).ToList();
        var notDue = ordered.Where(i => i.DueDate > asOf).ToList();

        var accrued = 0m;
        int? current = null;
        if (notDue.Count > 0)
        {
            var next = notDue[0];
            var index = ordered.IndexOf(next);
            var periodStart = index == 0 ? loanStart : ordered[index - 1].DueDate;
            accrued = AccruedInterest(next.InterestOutstanding, periodStart, next.DueDate, asOf);
            current = next.Number;
        }

        return new SettlementQuote(
            asOf,
            due.Sum(i => i.InterestOutstanding),
            due.Sum(i => i.PrincipalOutstanding),
            notDue.Sum(i => i.PrincipalOutstanding),
            accrued,
            notDue.Sum(i => i.InterestOutstanding) - accrued,
            current);
    }

    /// <summary>The share of a month's interest for the days from the start of the period to <paramref name="asOf"/>.</summary>
    public static decimal AccruedInterest(decimal periodInterest, DateOnly periodStart, DateOnly periodEnd, DateOnly asOf)
    {
        var days = periodEnd.DayNumber - periodStart.DayNumber;
        if (days <= 0)
        {
            return periodInterest;
        }

        var elapsed = Math.Clamp(asOf.DayNumber - periodStart.DayNumber, 0, days);
        return Money.Round(periodInterest * elapsed / days);
    }
}
