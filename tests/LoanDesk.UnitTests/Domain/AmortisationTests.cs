using LoanDesk.Domain.Loans;

namespace LoanDesk.UnitTests.Domain;

public class AmortisationTests
{
    [Theory]
    [InlineData(12000, 12, 12, 1066.19)]
    [InlineData(10000, 12, 24, 470.73)]
    [InlineData(12000, 10, 24, 553.74)]
    [InlineData(100000, 6, 360, 599.55)]
    [InlineData(200000, 5, 360, 1073.64)]
    [InlineData(1200, 0, 6, 200)]
    [InlineData(1000, 0, 3, 333.33)]
    public void Instalment_matches_the_annuity_formula(decimal principal, decimal annualRate, int months, decimal expected)
    {
        Assert.Equal(expected, Amortisation.Instalment(principal, LoanTerms.MonthlyRateFor(annualRate), months));
    }

    [Fact]
    public void Instalment_of_nothing_is_zero()
    {
        Assert.Equal(0m, Amortisation.Instalment(0m, 0.01m, 12));
    }

    [Fact]
    public void Instalment_needs_at_least_one_period()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Amortisation.Instalment(100m, 0.01m, 0));
    }

    [Fact]
    public void Largest_loan_at_the_highest_rate_and_longest_term_does_not_overflow()
    {
        var instalment = Amortisation.Instalment(10_000_000m, LoanTerms.MonthlyRateFor(100m), 480);

        Assert.Equal(833_333.33m, instalment);
    }

    [Fact]
    public void First_instalments_pay_the_monthly_interest_and_repay_the_rest()
    {
        var schedule = Amortisation.Schedule(TestData.Terms());

        Assert.Equal((1, new DateOnly(2025, 2, 15), 12_000m, 946.19m, 120.00m), (schedule[0].Number, schedule[0].DueDate, schedule[0].OpeningCapital, schedule[0].Principal, schedule[0].Interest));
        Assert.Equal((11_053.81m, 955.65m, 110.54m), (schedule[1].OpeningCapital, schedule[1].Principal, schedule[1].Interest));
    }

    [Fact]
    public void Every_line_charges_interest_on_the_capital_still_owed()
    {
        var schedule = Amortisation.Schedule(TestData.Terms(principal: 25_000m, rate: 9.75m, term: 60));

        Assert.All(schedule, line => Assert.Equal(Amortisation.InterestFor(line.OpeningCapital, LoanTerms.MonthlyRateFor(9.75m)), line.Interest));
        Assert.All(schedule.Skip(1).Zip(schedule), pair => Assert.Equal(pair.Second.ClosingCapital, pair.First.OpeningCapital));
    }

    [Theory]
    [InlineData(12000, 12, 12)]
    [InlineData(25000, 9.75, 60)]
    [InlineData(999.99, 29.9, 7)]
    [InlineData(1000, 0, 3)]
    [InlineData(480, 100, 480)]
    public void Capital_is_repaid_exactly_and_the_last_instalment_absorbs_the_rounding(decimal principal, decimal rate, int term)
    {
        var schedule = Amortisation.Schedule(LoanTerms.Create(principal, rate, term, TestData.Start));
        var instalment = Amortisation.Instalment(principal, LoanTerms.MonthlyRateFor(rate), term);

        Assert.Equal(principal, schedule.Sum(s => s.Principal));
        Assert.Equal(0m, schedule[^1].ClosingCapital);
        Assert.All(schedule.SkipLast(1), s => Assert.Equal(instalment, s.Total));
    }

    [Fact]
    public void Zero_interest_schedule_charges_no_interest()
    {
        var schedule = Amortisation.Schedule(TestData.Terms(principal: 1_000m, rate: 0m, term: 3));

        Assert.Equal([333.33m, 333.33m, 333.34m], schedule.Select(s => s.Total));
        Assert.All(schedule, s => Assert.Equal(0m, s.Interest));
    }

    [Fact]
    public void One_month_loan_repays_capital_and_one_month_of_interest()
    {
        var line = Assert.Single(Amortisation.Schedule(TestData.Terms(principal: 5_000m, rate: 12m, term: 1)));

        Assert.Equal((5_000m, 50m), (line.Principal, line.Interest));
    }

    [Fact]
    public void Keeping_the_instalment_uses_fewer_due_dates()
    {
        var slots = Enumerable.Range(1, 5).Select(n => new DueDateSlot(n, TestData.Start.AddMonths(n))).ToList();

        var schedule = Amortisation.WithInstalment(1_000m, 0m, 300m, slots);

        Assert.Equal([300m, 300m, 300m, 100m], schedule.Select(s => s.Principal));
    }

    [Fact]
    public void Keeping_the_instalment_pays_off_everything_on_the_last_date_if_needed()
    {
        var slots = Enumerable.Range(1, 2).Select(n => new DueDateSlot(n, TestData.Start.AddMonths(n))).ToList();

        var schedule = Amortisation.WithInstalment(1_000m, 0m, 300m, slots);

        Assert.Equal([300m, 700m], schedule.Select(s => s.Principal));
    }

    [Fact]
    public void Equal_instalments_keep_the_slot_numbers()
    {
        var slots = Enumerable.Range(5, 3).Select(n => new DueDateSlot(n, TestData.Start.AddMonths(n))).ToList();

        var schedule = Amortisation.EqualInstalments(3_000m, 0.01m, slots);

        Assert.Equal([5, 6, 7], schedule.Select(s => s.Number));
        Assert.Equal(slots.Select(s => s.DueDate), schedule.Select(s => s.DueDate));
        Assert.Equal(3_000m, schedule.Sum(s => s.Principal));
    }

    [Fact]
    public void No_capital_gives_an_empty_schedule()
    {
        Assert.Empty(Amortisation.WithInstalment(0m, 0.01m, 100m, [new DueDateSlot(1, TestData.Start)]));
    }

    [Fact]
    public void Slots_count_from_the_start_date()
    {
        var slots = Amortisation.Slots(TestData.Terms(), 3, 4);

        Assert.Equal([new DueDateSlot(3, new DateOnly(2025, 4, 15)), new DueDateSlot(4, new DateOnly(2025, 5, 15))], slots);
        Assert.Empty(Amortisation.Slots(TestData.Terms(), 5, 4));
    }

    [Fact]
    public void Summary_adds_up_the_schedule()
    {
        var schedule = Amortisation.Schedule(TestData.Terms());

        var summary = Amortisation.Summarise(schedule);

        Assert.Equal(1_066.19m, summary.Instalment);
        Assert.Equal(schedule.Sum(s => s.Interest), summary.TotalInterest);
        Assert.Equal(12_000m + summary.TotalInterest, summary.TotalRepayable);
        Assert.Equal(new DateOnly(2026, 1, 15), summary.LastDueDate);
    }

    [Fact]
    public void Summary_of_an_empty_schedule_is_zero()
    {
        Assert.Equal(new ScheduleSummary(0m, 0m, 0m, null), Amortisation.Summarise([]));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(1.01, 12)]
    [InlineData(1.005, 360)]
    public void Power_matches_repeated_multiplication(decimal value, int exponent)
    {
        var expected = 1m;
        for (var i = 0; i < exponent; i++)
        {
            expected *= value;
        }

        Assert.True(Math.Abs(expected - Amortisation.Power(value, exponent)) < 0.000000001m);
    }
}
