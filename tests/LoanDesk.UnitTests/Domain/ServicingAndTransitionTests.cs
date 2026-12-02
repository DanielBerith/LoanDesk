using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;
using static LoanDesk.UnitTests.TestData;

namespace LoanDesk.UnitTests.Domain;

public class ServicingTests
{
    private static ArrearsStatus Behind(decimal amount) =>
        new(Today, 0m, amount, 1, Today.AddDays(-10));

    private static ArrearsStatus UpToDate() => new(Today, 0m, 0m, 0, null);

    [Fact]
    public void Summary_adds_up_the_loan_reviews()
    {
        var summary = ServicingSummary.From(
        [
            new LoanReview(2, true, Behind(150m)),
            new LoanReview(1, false, Behind(50.5m)),
            new LoanReview(1, false, UpToDate()),
        ]);

        Assert.Equal(new ServicingSummary(3, 4, 1, 2, 200.5m), summary);
    }

    [Fact]
    public void Summary_of_no_loans_is_empty()
    {
        Assert.Equal(new ServicingSummary(0, 0, 0, 0, 0m), ServicingSummary.From([]));
    }

    [Fact]
    public void Run_records_who_ran_it_and_the_totals()
    {
        var run = new ServicingRun(Today, ServicingTrigger.Scheduled, " system ", new ServicingSummary(5, 3, 1, 2, 900m), Now);

        Assert.Equal((Today, ServicingTrigger.Scheduled, "system", Now), (run.RunDate, run.Trigger, run.RunBy, run.RanAt));
        Assert.Equal((5, 3, 1, 2, 900m), (run.LoansReviewed, run.InstalmentsFallenDue, run.LoansEnteredArrears, run.LoansInArrears, run.AmountInArrears));
    }
}

public class LoanTransitionTests
{
    [Theory]
    [InlineData(LoanStatus.Draft, LoanStatus.Active, true)]
    [InlineData(LoanStatus.Draft, LoanStatus.Cancelled, true)]
    [InlineData(LoanStatus.Active, LoanStatus.Settled, true)]
    [InlineData(LoanStatus.Draft, LoanStatus.Settled, false)]
    [InlineData(LoanStatus.Active, LoanStatus.Cancelled, false)]
    [InlineData(LoanStatus.Active, LoanStatus.Draft, false)]
    [InlineData(LoanStatus.Settled, LoanStatus.Active, false)]
    [InlineData(LoanStatus.Cancelled, LoanStatus.Draft, false)]
    public void Loan_transitions_follow_the_table(LoanStatus from, LoanStatus to, bool allowed)
    {
        Assert.Equal(allowed, Loan.Transitions.CanTransition(from, to));
    }

    [Fact]
    public void Settled_and_cancelled_are_final()
    {
        Assert.True(Loan.Transitions.IsFinal(LoanStatus.Settled));
        Assert.True(Loan.Transitions.IsFinal(LoanStatus.Cancelled));
        Assert.False(Loan.Transitions.IsFinal(LoanStatus.Draft));
    }

    [Fact]
    public void Invalid_transition_names_both_statuses()
    {
        var exception = Assert.Throws<InvalidStatusTransitionException>(() => Loan.Transitions.EnsureCanTransition(LoanStatus.Settled, LoanStatus.Active));

        Assert.Equal(("Loan", "Settled", "Active", "invalid_status_transition"), (exception.EntityName, exception.From, exception.To, exception.Code));
    }
}

public class MoneyAndGuardTests
{
    [Theory]
    [InlineData(1.005, 1.01)]
    [InlineData(1.004, 1.00)]
    [InlineData(-1.005, -1.01)]
    [InlineData(2.5, 2.5)]
    public void Money_rounds_half_away_from_zero(decimal value, decimal expected)
    {
        Assert.Equal(expected, Money.Round(value));
    }

    [Fact]
    public void Money_formats_with_two_decimals_whatever_the_culture()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1234.50", Money.Format(1_234.5m));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData(1.23, true)]
    [InlineData(1.234, false)]
    [InlineData(100, true)]
    public void Money_scale_allows_cents_only(decimal value, bool valid)
    {
        Assert.Equal(valid, Money.HasValidScale(value));
    }

    [Fact]
    public void Positive_amount_returns_the_value()
    {
        Assert.Equal(12.5m, Guard.PositiveAmount(12.5m, "Amount"));
    }

    [Fact]
    public void Optional_text_turns_blanks_into_null()
    {
        Assert.Null(Guard.OptionalText("  ", "Purpose", 10));
        Assert.Equal("Car", Guard.OptionalText(" Car ", "Purpose", 10));
    }

    [Fact]
    public void Guard_messages_name_the_field()
    {
        Assert.Equal("Amount must be greater than zero.", Assert.Throws<BusinessRuleException>(() => Guard.PositiveAmount(0m, "Amount")).Message);
        Assert.Equal("Amount can have at most 2 decimals.", Assert.Throws<BusinessRuleException>(() => Guard.PositiveAmount(0.001m, "Amount")).Message);
        Assert.Equal("Purpose must be at most 3 characters.", Assert.Throws<BusinessRuleException>(() => Guard.Text("Cars", "Purpose", 3)).Message);
    }
}
