using LoanDesk.Domain.Loans;
using static LoanDesk.UnitTests.TestData;

namespace LoanDesk.UnitTests.Domain;

public class SettlementCalculatorTests
{
    private static readonly DateOnly LoanStart = new(2025, 1, 1);

    /// <summary>Three instalments of 100 capital, due on the first of February, March and April.</summary>
    private static List<InstalmentPosition> Schedule() =>
    [
        Position(1, new DateOnly(2025, 2, 1), 100m, 10m),
        Position(2, new DateOnly(2025, 3, 1), 100m, 9m),
        Position(3, new DateOnly(2025, 4, 1), 100m, 8m),
    ];

    [Fact]
    public void Before_the_first_due_date_only_the_days_so_far_are_charged()
    {
        var quote = SettlementCalculator.Quote(Schedule(), LoanStart, new DateOnly(2025, 1, 11));

        Assert.Equal((0m, 0m, 300m), (quote.InterestDue, quote.CapitalDue, quote.CapitalNotYetDue));
        Assert.Equal(3.23m, quote.AccruedInterest);
        Assert.Equal(303.23m, quote.Total);
        Assert.Equal(27m - 3.23m, quote.InterestWaived);
        Assert.Equal(1, quote.CurrentInstalmentNumber);
    }

    [Fact]
    public void An_instalment_due_that_day_is_counted_as_due()
    {
        var quote = SettlementCalculator.Quote(Schedule(), LoanStart, new DateOnly(2025, 2, 1));

        Assert.Equal((10m, 100m, 200m, 0m), (quote.InterestDue, quote.CapitalDue, quote.CapitalNotYetDue, quote.AccruedInterest));
        Assert.Equal(310m, quote.Total);
        Assert.Equal(2, quote.CurrentInstalmentNumber);
    }

    [Fact]
    public void Payments_already_made_reduce_what_is_due()
    {
        var schedule = Schedule();
        schedule[0] = Position(1, new DateOnly(2025, 2, 1), 100m, 10m, principalPaid: 40m, interestPaid: 10m);

        var quote = SettlementCalculator.Quote(schedule, LoanStart, new DateOnly(2025, 2, 15));

        Assert.Equal((0m, 60m), (quote.InterestDue, quote.CapitalDue));
        Assert.Equal(4.5m, quote.AccruedInterest);
        Assert.Equal(264.5m, quote.Total);
    }

    [Fact]
    public void After_the_last_due_date_everything_is_due_and_nothing_accrues()
    {
        var quote = SettlementCalculator.Quote(Schedule(), LoanStart, new DateOnly(2025, 5, 1));

        Assert.Equal((27m, 300m, 0m, 0m, 0m), (quote.InterestDue, quote.CapitalDue, quote.CapitalNotYetDue, quote.AccruedInterest, quote.InterestWaived));
        Assert.Null(quote.CurrentInstalmentNumber);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(15, 50)]
    [InlineData(30, 100)]
    [InlineData(45, 100)]
    public void Accrued_interest_grows_with_the_days_of_the_period(int daysAfterStart, decimal expected)
    {
        var start = new DateOnly(2025, 6, 1);

        Assert.Equal(expected, SettlementCalculator.AccruedInterest(100m, start, start.AddDays(30), start.AddDays(daysAfterStart)));
    }

    [Fact]
    public void Accrued_interest_is_rounded_to_cents()
    {
        Assert.Equal(38.71m, SettlementCalculator.AccruedInterest(120m, new DateOnly(2025, 1, 15), new DateOnly(2025, 2, 15), new DateOnly(2025, 1, 25)));
    }

    [Fact]
    public void A_period_without_days_accrues_in_full()
    {
        var date = new DateOnly(2025, 6, 1);

        Assert.Equal(7m, SettlementCalculator.AccruedInterest(7m, date, date, date));
    }
}

public class ArrearsCalculatorTests
{
    private static readonly DateOnly Due = new(2025, 3, 1);

    [Fact]
    public void An_instalment_due_today_is_not_in_arrears()
    {
        var status = ArrearsCalculator.Assess([Position(1, Due, 100m, 10m)], Due);

        Assert.False(status.IsInArrears);
        Assert.Equal((0m, 0, (DateOnly?)null, (ArrearsBucket?)null), (status.Amount, status.DaysInArrears, status.OldestDueDate, status.Bucket));
    }

    [Fact]
    public void The_day_after_the_due_date_it_is_one_day_in_arrears()
    {
        var status = ArrearsCalculator.Assess([Position(1, Due, 100m, 10m)], Due.AddDays(1));

        Assert.Equal((true, 110m, 1, ArrearsBucket.Days1To30), (status.IsInArrears, status.Amount, status.DaysInArrears, status.Bucket));
    }

    [Fact]
    public void Days_count_from_the_oldest_unpaid_instalment()
    {
        IReadOnlyList<InstalmentPosition> instalments =
        [
            Position(1, Due, 100m, 10m, principalPaid: 100m, interestPaid: 10m),
            Position(2, Due.AddMonths(1), 100m, 9m, principalPaid: 30m, interestPaid: 9m),
            Position(3, Due.AddMonths(2), 100m, 8m),
            Position(4, Due.AddMonths(3), 100m, 7m),
        ];

        var status = ArrearsCalculator.Assess(instalments, Due.AddMonths(2).AddDays(5));

        Assert.Equal((2, Due.AddMonths(1), 8m, 170m), (status.InstalmentsInArrears, status.OldestDueDate!.Value, status.InterestInArrears, status.CapitalInArrears));
        Assert.Equal(35, status.DaysInArrears);
    }

    [Theory]
    [InlineData(1, ArrearsBucket.Days1To30)]
    [InlineData(30, ArrearsBucket.Days1To30)]
    [InlineData(31, ArrearsBucket.Days31To60)]
    [InlineData(60, ArrearsBucket.Days31To60)]
    [InlineData(61, ArrearsBucket.Days61To90)]
    [InlineData(90, ArrearsBucket.Days61To90)]
    [InlineData(91, ArrearsBucket.Over90Days)]
    [InlineData(1000, ArrearsBucket.Over90Days)]
    public void Buckets_follow_the_days_in_arrears(int days, ArrearsBucket expected)
    {
        Assert.Equal(expected, ArrearsCalculator.BucketFor(days));
        var (min, max) = ArrearsCalculator.DaysIn(expected);
        Assert.InRange(days, min, max);
    }

    [Fact]
    public void A_loan_that_is_not_behind_has_no_bucket()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ArrearsCalculator.BucketFor(0));
    }

    [Fact]
    public void Fully_paid_instalments_are_never_in_arrears()
    {
        var status = ArrearsCalculator.Assess([Position(1, Due, 100m, 10m, 100m, 10m)], Due.AddYears(1));

        Assert.False(status.IsInArrears);
    }
}
