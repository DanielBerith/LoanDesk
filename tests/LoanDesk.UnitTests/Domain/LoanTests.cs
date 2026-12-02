using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;
using static LoanDesk.UnitTests.TestData;

namespace LoanDesk.UnitTests.Domain;

public class LoanLifecycleTests
{
    [Fact]
    public void New_loan_is_a_draft_without_a_schedule()
    {
        var loan = Draft();

        Assert.Equal((LoanStatus.Draft, 0m, (DateOnly?)null, "officer1"), (loan.Status, loan.InstalmentAmount, loan.MaturityDate, loan.CreatedBy));
        Assert.Empty(loan.Instalments);
        Assert.Equal([LoanStatus.Active, LoanStatus.Cancelled], loan.AllowedTransitions);
        Assert.Equal(0m, loan.CapitalOutstanding);
    }

    [Fact]
    public void Draft_terms_can_be_changed()
    {
        var loan = Draft();

        loan.ChangeTerms(Terms(principal: 5_000m, rate: 7.5m, term: 6), "  New purpose ");

        Assert.Equal((5_000m, 7.5m, 6, "New purpose"), (loan.Principal, loan.AnnualInterestRate, loan.TermMonths, loan.Purpose));
    }

    [Fact]
    public void Active_loan_terms_cannot_be_changed()
    {
        var loan = Active();

        var exception = Assert.Throws<BusinessRuleException>(() => loan.ChangeTerms(Terms(principal: 1_000m), null));

        Assert.Equal("loan_not_draft", exception.Code);
    }

    [Fact]
    public void Activation_stores_the_schedule()
    {
        var loan = Active();

        Assert.Equal((LoanStatus.Active, 1_066.19m, new DateOnly(2026, 1, 15), "officer1"), (loan.Status, loan.InstalmentAmount, loan.MaturityDate, loan.ActivatedBy));
        Assert.Equal(12, loan.Instalments.Count);
        Assert.Equal(12_000m, loan.Instalments.Sum(i => i.PrincipalDue));
        Assert.Equal(12_000m, loan.CapitalOutstanding);
        Assert.Equal([LoanStatus.Settled], loan.AllowedTransitions);
    }

    [Fact]
    public void Loan_can_be_activated_up_to_thirty_days_before_it_starts()
    {
        var loan = Draft(start: Today.AddDays(30));

        loan.Activate("officer1", Today, Now);

        Assert.Equal(LoanStatus.Active, loan.Status);
    }

    [Fact]
    public void Loan_starting_later_cannot_be_activated_yet()
    {
        var loan = Draft(start: Today.AddDays(31));

        var exception = Assert.Throws<BusinessRuleException>(() => loan.Activate("officer1", Today, Now));

        Assert.Equal("start_date_too_far", exception.Code);
        Assert.Equal("Loan 1 starts on 2026-04-16 and can be activated from 2026-03-17.", exception.Message);
        Assert.Empty(loan.Instalments);
    }

    [Fact]
    public void Activating_twice_is_an_invalid_transition()
    {
        var loan = Active();

        Assert.Throws<InvalidStatusTransitionException>(() => loan.Activate("officer1", Today, Now));
        Assert.Equal(12, loan.Instalments.Count);
    }

    [Fact]
    public void Draft_can_be_cancelled_with_a_reason()
    {
        var loan = Draft();

        loan.Cancel("officer2", " Withdrawn ", Now);

        Assert.Equal((LoanStatus.Cancelled, "officer2", "Withdrawn", (DateTimeOffset?)Now), (loan.Status, loan.CancelledBy, loan.CancellationReason, loan.CancelledAt));
        Assert.Empty(loan.AllowedTransitions);
    }

    [Fact]
    public void Active_loan_cannot_be_cancelled()
    {
        var exception = Assert.Throws<InvalidStatusTransitionException>(() => Active().Cancel("officer2", "Too late", Now));

        Assert.Equal("Loan cannot move from Active to Cancelled.", exception.Message);
    }

    [Fact]
    public void Settlement_quote_needs_an_active_loan()
    {
        Assert.Equal("loan_not_active", Assert.Throws<BusinessRuleException>(() => Draft().QuoteSettlement(Today)).Code);
    }
}

public class LoanPaymentTests
{
    private static readonly DateOnly FirstDue = new(2025, 2, 15);

    [Fact]
    public void Paying_an_instalment_on_its_due_date_completes_it()
    {
        var loan = Active();

        var payment = Pay(loan, FirstDue, 1_066.19m, reference: "REF-1");

        var first = loan.Instalments.Single(i => i.Number == 1);
        Assert.Equal((true, (DateOnly?)FirstDue), (first.Position.IsPaid, first.PaidOn));
        Assert.Equal((120m, 946.19m, 0m, "REF-1", "cashier1"), (payment.InterestPaid, payment.PrincipalPaid, payment.CapitalPrepaid, payment.Reference, payment.RecordedBy));
        Assert.Equal((1_066.19m, 120m, 946.19m, 11_053.81m), (loan.TotalPaid, loan.InterestPaid, loan.CapitalPaid, loan.CapitalOutstanding));
        Assert.Equal(FirstDue, loan.LastPaymentDate);
    }

    [Fact]
    public void Part_payment_leaves_the_instalment_open()
    {
        var loan = Active();

        Pay(loan, FirstDue, 500m);

        var first = loan.Instalments.Single(i => i.Number == 1).Position;
        Assert.Equal((120m, 380m, 566.19m), (first.InterestPaid, first.PrincipalPaid, first.Outstanding));
    }

    [Fact]
    public void Payments_are_recorded_against_the_allocations()
    {
        var loan = Active();

        var payment = Pay(loan, new DateOnly(2025, 3, 20), 1_500m);

        Assert.Equal([(1, 120m, 946.19m), (2, 110.54m, 323.27m)], payment.Allocations.Select(a => (a.InstalmentNumber, a.Interest, a.Principal)));
    }

    [Fact]
    public void Payment_needs_an_active_loan()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Pay(Draft(), FirstDue, 100m));

        Assert.Equal("loan_not_active", exception.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10.001)]
    public void Payment_amount_must_be_positive_cents(decimal amount)
    {
        Assert.Equal("invalid_amount", Assert.Throws<BusinessRuleException>(() => Pay(Active(), FirstDue, amount)).Code);
    }

    [Fact]
    public void Payment_cannot_be_dated_before_the_loan_started()
    {
        Assert.Equal("payment_before_start", Assert.Throws<BusinessRuleException>(() => Pay(Active(), Start.AddDays(-1), 100m)).Code);
    }

    [Fact]
    public void Payment_cannot_be_dated_in_the_future()
    {
        Assert.Equal("payment_in_future", Assert.Throws<BusinessRuleException>(() => Pay(Active(), Today.AddDays(1), 100m)).Code);
    }

    [Fact]
    public void Payments_are_recorded_in_date_order()
    {
        var loan = Active();
        Pay(loan, new DateOnly(2025, 3, 15), 100m);

        var exception = Assert.Throws<BusinessRuleException>(() => Pay(loan, new DateOnly(2025, 3, 14), 100m));

        Assert.Equal("payment_out_of_order", exception.Code);
        Assert.Equal(100m, loan.TotalPaid);
    }

    [Fact]
    public void Two_payments_on_the_same_day_are_allowed()
    {
        var loan = Active();
        Pay(loan, FirstDue, 100m);

        Pay(loan, FirstDue, 100m);

        Assert.Equal(200m, loan.TotalPaid);
    }

    [Fact]
    public void Refused_payment_changes_nothing()
    {
        var loan = Active();
        Pay(loan, FirstDue, 1_066.19m);

        Assert.Throws<BusinessRuleException>(() => Pay(loan, FirstDue, 50_000m));

        Assert.Equal(1_066.19m, loan.TotalPaid);
        Assert.Equal(12, loan.Instalments.Count);
        Assert.Single(loan.Payments);
    }

    [Fact]
    public void Overpayment_reducing_the_term_keeps_the_instalment_and_ends_sooner()
    {
        var loan = Active();

        var payment = Pay(loan, FirstDue, 1_066.19m + 3_000m);

        Assert.Equal((3_000m, OverpaymentOption.ReduceTerm), (payment.CapitalPrepaid, payment.OverpaymentOption!.Value));
        Assert.Equal(1_066.19m, loan.InstalmentAmount);
        Assert.Equal(9, loan.Instalments.Count);
        Assert.Equal(new DateOnly(2025, 10, 15), loan.MaturityDate);
        Assert.Equal(8_053.81m, loan.Positions.Where(p => !p.IsPaid).Sum(p => p.PrincipalDue));
        Assert.Equal(80.54m, loan.Instalments.Single(i => i.Number == 2).InterestDue);
        Assert.Equal(8_053.81m, loan.CapitalOutstanding);
    }

    [Fact]
    public void Overpayment_reducing_the_instalment_keeps_the_term()
    {
        var loan = Active();

        Pay(loan, FirstDue, 1_066.19m + 3_000m, OverpaymentOption.ReduceInstalment);

        Assert.Equal(12, loan.Instalments.Count);
        Assert.Equal(Amortisation.Instalment(8_053.81m, 0.01m, 11), loan.InstalmentAmount);
        Assert.True(loan.InstalmentAmount < 1_066.19m);
        Assert.Equal(new DateOnly(2026, 1, 15), loan.MaturityDate);
        Assert.All(loan.Positions.Skip(1).SkipLast(1), p => Assert.Equal(loan.InstalmentAmount, p.TotalDue));
    }

    [Fact]
    public void Paying_every_instalment_settles_the_loan_at_maturity()
    {
        var loan = Active();

        PayInstalments(loan, 12);

        Assert.Equal((LoanStatus.Settled, (DateOnly?)new DateOnly(2026, 1, 15), 0m), (loan.Status, loan.SettledOn, loan.CapitalOutstanding));
        Assert.Equal(12_000m, loan.CapitalPaid);
        var settled = Assert.Single(loan.DequeueDomainEvents().OfType<LoanSettled>());
        Assert.False(settled.Early);
        Assert.Equal((loan.TotalPaid, loan.InterestPaid, 12_000m + loan.InterestPaid), (settled.TotalPaid, settled.InterestPaid, loan.TotalPaid));
    }

    [Fact]
    public void Paying_the_settlement_quote_settles_early_and_waives_later_interest()
    {
        var loan = Active();
        Pay(loan, FirstDue, 1_066.19m);
        var settlementDate = new DateOnly(2025, 3, 1);
        var quote = loan.QuoteSettlement(settlementDate);

        var payment = Pay(loan, settlementDate, quote.Total);

        Assert.True(payment.IsSettlement);
        Assert.Equal((LoanStatus.Settled, (DateOnly?)settlementDate, (DateOnly?)settlementDate), (loan.Status, loan.SettledOn, loan.MaturityDate));
        Assert.Equal(2, loan.Instalments.Count);
        var last = loan.Instalments.Single(i => i.Number == 2);
        Assert.Equal((settlementDate, quote.AccruedInterest, 11_053.81m), (last.DueDate, last.InterestDue, last.PrincipalDue));
        Assert.Equal(55.27m, quote.AccruedInterest);
        Assert.True(Assert.Single(loan.DequeueDomainEvents().OfType<LoanSettled>()).Early);
    }

    [Fact]
    public void Settled_loan_takes_no_more_payments()
    {
        var loan = Active();
        PayInstalments(loan, 12);

        Assert.Equal("loan_not_active", Assert.Throws<BusinessRuleException>(() => Pay(loan, Today, 1m)).Code);
    }
}

/// <summary>Review tests use a loan from 10 January 2026, so on the test date (16 March 2026) two instalments have fallen due.</summary>
public class LoanReviewTests
{
    private static readonly DateOnly LoanStart = new(2026, 1, 10);
    private static readonly DateOnly FirstDue = new(2026, 2, 10);

    private static Loan RecentLoan() => Active(start: LoanStart);

    [Fact]
    public void Review_raises_instalment_due_once_for_each_unpaid_instalment()
    {
        var loan = RecentLoan();

        var first = loan.Review(Today, Now);
        var second = loan.Review(Today, Now);

        Assert.Equal((2, 0), (first.InstalmentsFallenDue, second.InstalmentsFallenDue));
        var due = loan.DequeueDomainEvents().OfType<InstalmentDue>().ToList();
        Assert.Equal([(1, FirstDue, 1_066.19m), (2, new DateOnly(2026, 3, 10), 1_066.19m)], due.Select(e => (e.InstalmentNumber, e.DueDate, e.AmountDue)));
        Assert.All(loan.Instalments.Where(i => i.Number <= 2), i => Assert.True(i.DueNoticeRaised));
    }

    [Fact]
    public void Instalment_paid_before_the_review_raises_no_due_event()
    {
        var loan = RecentLoan();
        Pay(loan, FirstDue, 1_066.19m);

        var review = loan.Review(FirstDue, Now);

        Assert.Equal(0, review.InstalmentsFallenDue);
        Assert.Empty(loan.DequeueDomainEvents());
    }

    [Fact]
    public void Instalment_due_today_is_not_arrears()
    {
        var loan = RecentLoan();

        var review = loan.Review(FirstDue, Now);

        Assert.False(review.EnteredArrears);
        Assert.Null(loan.ArrearsSince);
        Assert.IsType<InstalmentDue>(Assert.Single(loan.DequeueDomainEvents()));
    }

    [Fact]
    public void Falling_behind_raises_loan_in_arrears_once()
    {
        var loan = RecentLoan();

        var first = loan.Review(Today, Now);
        var second = loan.Review(Today.AddDays(10), Now);

        Assert.Equal((true, false), (first.EnteredArrears, second.EnteredArrears));
        Assert.Equal(FirstDue, loan.ArrearsSince);
        var arrears = Assert.Single(loan.DequeueDomainEvents().OfType<LoanInArrears>());
        Assert.Equal((2_132.38m, FirstDue, 34), (arrears.ArrearsAmount, arrears.OldestDueDate, arrears.DaysInArrears));
    }

    [Fact]
    public void Paying_the_arrears_clears_the_flag_and_a_new_shortfall_raises_the_event_again()
    {
        var loan = RecentLoan();
        loan.Review(Today, Now);

        Pay(loan, Today, 2_132.38m);
        Assert.Null(loan.ArrearsSince);

        loan.DequeueDomainEvents();
        var later = loan.Review(new DateOnly(2026, 4, 20), Now);
        Assert.True(later.EnteredArrears);
        Assert.Single(loan.DequeueDomainEvents().OfType<LoanInArrears>());
    }

    [Fact]
    public void Part_payment_keeps_the_loan_in_arrears()
    {
        var loan = RecentLoan();
        loan.Review(Today, Now);

        Pay(loan, Today, 1_200m);

        Assert.Equal(FirstDue, loan.ArrearsSince);
    }

    [Fact]
    public void Review_ignores_loans_that_are_not_active()
    {
        var loan = Draft();

        var review = loan.Review(Today, Now);

        Assert.Equal((0, false, false), (review.InstalmentsFallenDue, review.EnteredArrears, review.Arrears.IsInArrears));
        Assert.False(loan.HasDomainEvents);
    }
}
