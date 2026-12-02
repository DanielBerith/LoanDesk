using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

/// <summary>One line of a repayment schedule.</summary>
public sealed record ScheduledInstalment(int Number, DateOnly DueDate, decimal OpeningCapital, decimal Principal, decimal Interest)
{
    public decimal Total => Principal + Interest;

    public decimal ClosingCapital => OpeningCapital - Principal;
}

public sealed record DueDateSlot(int Number, DateOnly DueDate);

/// <summary>
/// Builds equal-instalment (annuity) schedules. Each instalment pays the interest on the capital still
/// owed for that month and repays the rest of the instalment as capital. Amounts are rounded to cents
/// and the last instalment absorbs the rounding, so the capital always comes to exactly zero.
/// </summary>
public static class Amortisation
{
    /// <summary>The equal monthly instalment that repays <paramref name="capital"/> over <paramref name="periods"/> months.</summary>
    public static decimal Instalment(decimal capital, decimal monthlyRate, int periods)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(periods);
        ArgumentOutOfRangeException.ThrowIfNegative(monthlyRate);
        if (capital <= 0m)
        {
            return 0m;
        }

        if (monthlyRate == 0m)
        {
            return Money.Round(capital / periods);
        }

        var growth = Power(1m + monthlyRate, periods);
        return Money.Round(capital * monthlyRate * growth / (growth - 1m));
    }

    public static decimal InterestFor(decimal capital, decimal monthlyRate) => Money.Round(capital * monthlyRate);

    public static IReadOnlyList<ScheduledInstalment> Schedule(LoanTerms terms) =>
        EqualInstalments(terms.Principal, terms.MonthlyRate, Slots(terms, 1, terms.TermMonths));

    /// <summary>The due dates of instalments <paramref name="first"/> to <paramref name="last"/>.</summary>
    public static IReadOnlyList<DueDateSlot> Slots(LoanTerms terms, int first, int last) =>
        Enumerable.Range(first, Math.Max(0, last - first + 1)).Select(n => new DueDateSlot(n, terms.DueDate(n))).ToList();

    /// <summary>Repays the capital in equal instalments over all the given due dates.</summary>
    public static IReadOnlyList<ScheduledInstalment> EqualInstalments(decimal capital, decimal monthlyRate, IReadOnlyList<DueDateSlot> slots) =>
        WithInstalment(capital, monthlyRate, Instalment(capital, monthlyRate, slots.Count), slots);

    /// <summary>
    /// Keeps the instalment amount and repays the capital over as few of the given due dates as needed.
    /// The last instalment used repays whatever capital is left.
    /// </summary>
    public static IReadOnlyList<ScheduledInstalment> WithInstalment(
        decimal capital,
        decimal monthlyRate,
        decimal instalment,
        IReadOnlyList<DueDateSlot> slots)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capital);
        var schedule = new List<ScheduledInstalment>(slots.Count);
        var remaining = capital;
        for (var i = 0; i < slots.Count && remaining > 0m; i++)
        {
            var interest = InterestFor(remaining, monthlyRate);
            var principal = i == slots.Count - 1
                ? remaining
                : Math.Min(Math.Max(instalment - interest, 0m), remaining);
            schedule.Add(new ScheduledInstalment(slots[i].Number, slots[i].DueDate, remaining, principal, interest));
            remaining -= principal;
        }

        return schedule;
    }

    public static ScheduleSummary Summarise(IReadOnlyCollection<ScheduledInstalment> schedule) => new(
        schedule.Count == 0 ? 0m : schedule.First().Total,
        schedule.Sum(i => i.Interest),
        schedule.Sum(i => i.Total),
        schedule.Count == 0 ? null : schedule.Max(i => i.DueDate));

    /// <summary>Raises a decimal to a whole power by repeated squaring, keeping decimal precision.</summary>
    public static decimal Power(decimal value, int exponent)
    {
        var result = 1m;
        var factor = value;
        while (exponent > 0)
        {
            if ((exponent & 1) == 1)
            {
                result *= factor;
            }

            exponent >>= 1;
            if (exponent > 0)
            {
                factor *= factor;
            }
        }

        return result;
    }
}

public sealed record ScheduleSummary(decimal Instalment, decimal TotalInterest, decimal TotalRepayable, DateOnly? LastDueDate);
