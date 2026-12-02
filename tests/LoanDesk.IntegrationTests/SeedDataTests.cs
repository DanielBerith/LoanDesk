using LoanDesk.Application.Arrears;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.Application.Loans;
using LoanDesk.Application.Payments;
using LoanDesk.Application.Servicing;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

/// <summary>
/// The seed data at the test clock's date (16 March 2026). Every seeded loan has a different principal,
/// so the tests find them by principal.
/// </summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<IReadOnlyList<LoanSummaryDto>> LoansAsync() =>
        (await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>("/api/loans?pageSize=100")).Items;

    private async Task<LoanDto> LoanAsync(decimal principal) =>
        await _api.GetLoanAsync(Assert.Single(await LoansAsync(), l => l.Principal == principal).Id);

    [Fact]
    public async Task Seed_has_loans_in_every_status()
    {
        var loans = await LoansAsync();

        Assert.Equal(9, loans.Count);
        Assert.Equal(
            [(LoanStatus.Draft, 1), (LoanStatus.Active, 5), (LoanStatus.Settled, 2), (LoanStatus.Cancelled, 1)],
            Enum.GetValues<LoanStatus>().Select(s => (s, loans.Count(l => l.Status == s))));
    }

    [Fact]
    public async Task Fifth_borrower_is_inactive()
    {
        var borrowers = (await _api.Client.GetOkAsync<PagedResult<BorrowerDto>>("/api/borrowers?pageSize=100")).Items;

        Assert.Equal(5, borrowers.Count);
        Assert.Equal("B005", Assert.Single(borrowers, b => !b.IsActive).BorrowerNumber);
    }

    [Fact]
    public async Task Up_to_date_loan_owes_nothing_overdue()
    {
        var loan = await LoanAsync(12_000m);

        Assert.Equal((LoanStatus.Active, 0m, 5, (DateOnly?)null), (loan.Status, loan.Balance!.ArrearsAmount, loan.Balance.InstalmentsPaid, loan.ArrearsSince));
        Assert.Equal(TestApi.Today, loan.Balance.NextDueDate);
    }

    [Fact]
    public async Task Arrears_report_has_a_part_paid_loan_and_one_more_than_ninety_days_behind()
    {
        var report = await _api.Client.GetOkAsync<ArrearsReportDto>("/api/arrears");

        Assert.Equal(
            [("B003", 120, ArrearsBucket.Over90Days, 4), ("B002", 59, ArrearsBucket.Days31To60, 2)],
            report.Loans.Items.Select(l => (l.BorrowerNumber, l.DaysInArrears, l.Bucket, l.InstalmentsInArrears)));
        Assert.Equal(report.Loans.Items.Sum(l => l.ArrearsAmount), report.TotalInArrears);
    }

    [Fact]
    public async Task Overpayment_reducing_the_term_kept_the_instalment_and_ended_sooner()
    {
        var loan = await LoanAsync(10_000m);
        var original = await _api.Client.GetOkAsync<ScheduleDto>($"/api/loans/schedule-preview?principal=10000&annualInterestRate=12&termMonths=24&startDate={TestApi.Date(loan.StartDate)}");
        var schedule = await _api.ScheduleAsync(loan.Id);

        Assert.Equal(original.InstalmentAmount, loan.InstalmentAmount);
        Assert.True(schedule.Instalments.Count < 24);
        Assert.True(loan.MaturityDate < original.MaturityDate);
        Assert.Equal((0m, (DateOnly?)null), (loan.Balance!.ArrearsAmount, loan.ArrearsSince));
    }

    [Fact]
    public async Task Overpayment_reducing_the_instalment_kept_the_term()
    {
        var loan = await LoanAsync(8_000m);
        var original = await _api.Client.GetOkAsync<ScheduleDto>($"/api/loans/schedule-preview?principal=8000&annualInterestRate=9&termMonths=18&startDate={TestApi.Date(loan.StartDate)}");
        var payments = await _api.Client.GetOkAsync<PagedResult<PaymentDto>>($"/api/loans/{loan.Id}/payments");

        Assert.True(loan.InstalmentAmount < original.InstalmentAmount);
        Assert.Equal(original.MaturityDate, loan.MaturityDate);
        var overpayment = Assert.Single(payments.Items, p => p.CapitalPrepaid > 0m);
        Assert.Equal((1_000m, OverpaymentOption.ReduceInstalment), (overpayment.CapitalPrepaid, overpayment.OverpaymentOption!.Value));
    }

    [Fact]
    public async Task Early_settlement_closed_the_loan_before_maturity()
    {
        var loan = await LoanAsync(3_000m);
        var payments = await _api.Client.GetOkAsync<PagedResult<PaymentDto>>($"/api/loans/{loan.Id}/payments");
        var statement = await _api.StatementAsync(loan.Id);

        Assert.Equal((LoanStatus.Settled, new DateOnly(2026, 2, 26)), (loan.Status, loan.SettledOn!.Value));
        Assert.Equal("SETTLE-1", Assert.Single(payments.Items, p => p.IsSettlement).Reference);
        Assert.Equal(0m, statement.ClosingBalance);
    }

    [Fact]
    public async Task Interest_free_loan_was_repaid_on_schedule()
    {
        var loan = await LoanAsync(1_200m);

        Assert.Equal((LoanStatus.Settled, new DateOnly(2026, 2, 16), new DateOnly(2026, 2, 16)), (loan.Status, loan.SettledOn!.Value, loan.MaturityDate!.Value));
        Assert.Equal((1_200m, 0m, 6), (loan.Balance!.TotalPaid, loan.Balance.InterestPaid, loan.Balance.InstalmentsPaid));
    }

    [Fact]
    public async Task Draft_and_cancelled_loans_start_in_the_future()
    {
        var draft = await LoanAsync(15_000m);
        var cancelled = await LoanAsync(2_500m);

        Assert.Equal((LoanStatus.Draft, new DateOnly(2026, 3, 30)), (draft.Status, draft.StartDate));
        Assert.Equal((LoanStatus.Cancelled, "Borrower withdrew the application"), (cancelled.Status, cancelled.CancellationReason));
    }

    [Fact]
    public async Task Seed_ends_with_a_servicing_run_that_flags_the_arrears()
    {
        var run = Assert.Single((await _api.Client.GetOkAsync<PagedResult<ServicingRunDto>>("/api/servicing/runs")).Items);
        var flagged = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>("/api/loans?inArrears=true");

        Assert.Equal((ServicingTrigger.Manual, "system", 5, 2, 2), (run.Trigger, run.RunBy, run.LoansReviewed, run.LoansEnteredArrears, run.LoansInArrears));
        Assert.Equal([20_000m, 5_000m], flagged.Items.OrderByDescending(l => l.CapitalOutstanding).Select(l => l.Principal));
    }
}
