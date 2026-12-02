using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;
using static LoanDesk.UnitTests.TestData;

namespace LoanDesk.UnitTests.Domain;

public class PaymentAllocatorTests
{
    private static readonly DateOnly LoanStart = new(2025, 1, 1);
    private static readonly DateOnly MarchFifth = new(2025, 3, 5);

    /// <summary>Instalments of 100 capital due on 1 February, 1 March and 1 April.</summary>
    private static List<InstalmentPosition> Schedule() =>
    [
        Position(1, new DateOnly(2025, 2, 1), 100m, 10m),
        Position(2, new DateOnly(2025, 3, 1), 100m, 9m),
        Position(3, new DateOnly(2025, 4, 1), 100m, 8m),
    ];

    private static PaymentPlan Plan(decimal amount, DateOnly? date = null, List<InstalmentPosition>? schedule = null) =>
        PaymentAllocator.Plan(schedule ?? Schedule(), LoanStart, amount, date ?? MarchFifth);

    [Fact]
    public void Part_payment_goes_to_the_interest_of_the_oldest_instalment_first()
    {
        var plan = Plan(15m);

        Assert.Equal([new InstalmentAllocation(1, 10m, 5m)], plan.Allocations);
        Assert.Equal((10m, 5m, 0m, false), (plan.InterestPaid, plan.CapitalPaid, plan.CapitalPrepaid, plan.IsSettlement));
    }

    [Fact]
    public void Oldest_instalment_is_cleared_before_the_next_one()
    {
        var plan = Plan(150m);

        Assert.Equal([new InstalmentAllocation(1, 10m, 100m), new InstalmentAllocation(2, 9m, 31m)], plan.Allocations);
    }

    [Fact]
    public void Interest_already_paid_is_skipped()
    {
        var schedule = Schedule();
        schedule[0] = Position(1, new DateOnly(2025, 2, 1), 100m, 10m, interestPaid: 4m);

        var plan = Plan(10m, schedule: schedule);

        Assert.Equal(new InstalmentAllocation(1, 6m, 4m), Assert.Single(plan.Allocations));
    }

    [Fact]
    public void Fully_paid_instalments_are_skipped()
    {
        var schedule = Schedule();
        schedule[0] = Position(1, new DateOnly(2025, 2, 1), 100m, 10m, 100m, 10m);

        var plan = Plan(109m, schedule: schedule);

        Assert.Equal(new InstalmentAllocation(2, 9m, 100m), Assert.Single(plan.Allocations));
    }

    [Fact]
    public void Only_instalments_due_by_the_payment_date_are_paid()
    {
        var plan = Plan(110m, new DateOnly(2025, 2, 1));

        Assert.Equal(new InstalmentAllocation(1, 10m, 100m), Assert.Single(plan.Allocations));
        Assert.Equal(0m, plan.CapitalPrepaid);
    }

    [Fact]
    public void Money_left_after_everything_due_reduces_the_capital()
    {
        var plan = Plan(250m);

        Assert.Equal(2, plan.Allocations.Count);
        Assert.Equal((31m, 219m + 31m, 250m), (plan.CapitalPrepaid, plan.CapitalPaid + plan.InterestPaid, plan.Total));
    }

    [Fact]
    public void Paying_the_settlement_amount_settles_the_loan()
    {
        var plan = Plan(320.03m);

        Assert.True(plan.IsSettlement);
        Assert.Equal(new InstalmentAllocation(3, 1.03m, 100m), plan.Allocations[^1]);
        Assert.Equal((0m, 20.03m, 300m), (plan.CapitalPrepaid, plan.InterestPaid, plan.CapitalPaid));
        Assert.Equal(6.97m, plan.Settlement!.InterestWaived);
    }

    [Fact]
    public void Settling_on_a_due_date_charges_no_interest_for_the_new_month()
    {
        var plan = Plan(310m, new DateOnly(2025, 2, 1));

        Assert.True(plan.IsSettlement);
        Assert.Equal([new InstalmentAllocation(1, 10m, 100m), new InstalmentAllocation(2, 0m, 200m)], plan.Allocations);
    }

    [Fact]
    public void Paying_more_than_the_settlement_amount_is_refused()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Plan(320.04m));

        Assert.Equal("payment_exceeds_settlement", exception.Code);
        Assert.Equal("The payment of 320.04 is more than the 320.03 needed to settle the loan on 2025-03-05.", exception.Message);
    }

    [Fact]
    public void An_overpayment_cannot_repay_all_the_capital_without_the_accrued_interest()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Plan(319.5m));

        Assert.Equal("overpayment_covers_capital", exception.Code);
        Assert.Contains("Pay 320.03 to settle the loan on 2025-03-05.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void After_the_last_due_date_anything_above_the_balance_is_refused()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Plan(327.01m, new DateOnly(2025, 6, 1)));

        Assert.Equal("The payment of 327.01 is more than the 327.00 needed to settle the loan on 2025-06-01.", exception.Message);
    }

    [Fact]
    public void Paying_the_whole_balance_after_maturity_is_a_normal_payment()
    {
        var plan = Plan(327m, new DateOnly(2025, 6, 1));

        Assert.Equal(3, plan.Allocations.Count);
        Assert.False(plan.IsSettlement);
    }

    [Fact]
    public void Amount_must_be_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Plan(0m));
    }
}
