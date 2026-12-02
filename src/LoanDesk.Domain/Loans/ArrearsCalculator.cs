namespace LoanDesk.Domain.Loans;

public enum ArrearsBucket
{
    Days1To30,
    Days31To60,
    Days61To90,
    Over90Days,
}

/// <summary>How far behind a loan is on a given date.</summary>
public sealed record ArrearsStatus(
    DateOnly AsOf,
    decimal InterestInArrears,
    decimal CapitalInArrears,
    int InstalmentsInArrears,
    DateOnly? OldestDueDate)
{
    public decimal Amount => InterestInArrears + CapitalInArrears;

    public bool IsInArrears => InstalmentsInArrears > 0;

    /// <summary>Days since the oldest unpaid instalment fell due.</summary>
    public int DaysInArrears => OldestDueDate is { } oldest ? AsOf.DayNumber - oldest.DayNumber : 0;

    public ArrearsBucket? Bucket => IsInArrears ? ArrearsCalculator.BucketFor(DaysInArrears) : null;
}

public static class ArrearsCalculator
{
    public static ArrearsStatus Assess(IEnumerable<InstalmentPosition> instalments, DateOnly asOf)
    {
        var overdue = instalments.Where(i => i.IsOverdueOn(asOf)).OrderBy(i => i.DueDate).ThenBy(i => i.Number).ToList();
        return new ArrearsStatus(
            asOf,
            overdue.Sum(i => i.InterestOutstanding),
            overdue.Sum(i => i.PrincipalOutstanding),
            overdue.Count,
            overdue.Count == 0 ? null : overdue[0].DueDate);
    }

    public static ArrearsBucket BucketFor(int daysInArrears) => daysInArrears switch
    {
        <= 0 => throw new ArgumentOutOfRangeException(nameof(daysInArrears), "A loan in arrears is at least one day behind."),
        <= 30 => ArrearsBucket.Days1To30,
        <= 60 => ArrearsBucket.Days31To60,
        <= 90 => ArrearsBucket.Days61To90,
        _ => ArrearsBucket.Over90Days,
    };

    /// <summary>The range of days in arrears a bucket covers, for filtering.</summary>
    public static (int MinDays, int MaxDays) DaysIn(ArrearsBucket bucket) => bucket switch
    {
        ArrearsBucket.Days1To30 => (1, 30),
        ArrearsBucket.Days31To60 => (31, 60),
        ArrearsBucket.Days61To90 => (61, 90),
        ArrearsBucket.Over90Days => (91, int.MaxValue),
        _ => throw new ArgumentOutOfRangeException(nameof(bucket)),
    };
}
