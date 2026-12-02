using System.Net;
using LoanDesk.Application.Common;
using LoanDesk.Application.Payments;
using LoanDesk.Domain.Loans;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

/// <summary>Payments against 12,000 at 12% over 12 months from 10 January 2026; on the test date two instalments are overdue.</summary>
public class PaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const decimal TwoInstalments = 2_132.38m;
    private readonly TestApi _api = factory.Api("cashier1");

    [Fact]
    public async Task Payment_clears_the_oldest_instalments_interest_first()
    {
        var loan = await _api.ActiveLoanAsync();

        var response = await _api.PostPaymentAsync(loan.Id, TwoInstalments, reference: "PAY-1");

        var receipt = await response.ReadAsync<PaymentReceiptDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/loans/{loan.Id}/payments/{receipt.Payment.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal([new PaymentAllocationDto(1, 120m, 946.19m), new PaymentAllocationDto(2, 110.54m, 955.65m)], receipt.Payment.Allocations);
        Assert.Equal((TestApi.Today, 230.54m, 1_901.84m, "cashier1"), (receipt.Payment.PaymentDate, receipt.Payment.InterestPaid, receipt.Payment.PrincipalPaid, receipt.Payment.RecordedBy));
        Assert.Equal((LoanStatus.Active, 10_098.16m, 0m, 10), (receipt.LoanStatus, receipt.CapitalOutstanding, receipt.ArrearsAmount, receipt.InstalmentsRemaining));
    }

    [Fact]
    public async Task Part_payment_leaves_arrears_and_a_part_paid_instalment()
    {
        var loan = await _api.ActiveLoanAsync();

        var receipt = await _api.PayAsync(loan.Id, 500m, TestApi.FirstDue);

        Assert.Equal(new PaymentAllocationDto(1, 120m, 380m), Assert.Single(receipt.Payment.Allocations));
        Assert.Equal(TwoInstalments - 500m, receipt.ArrearsAmount);
        var first = (await _api.ScheduleAsync(loan.Id)).Instalments[0];
        Assert.Equal((566.19m, InstalmentState.Overdue, (DateOnly?)null), (first.Outstanding, first.State, first.PaidOn));
    }

    [Fact]
    public async Task Instalment_paid_on_time_records_the_payment_date()
    {
        var loan = await _api.ActiveLoanAsync();

        await _api.PayAsync(loan.Id, TestApi.Instalment, TestApi.FirstDue);

        var first = (await _api.ScheduleAsync(loan.Id)).Instalments[0];
        Assert.Equal((InstalmentState.Paid, (DateOnly?)TestApi.FirstDue), (first.State, first.PaidOn));
    }

    [Fact]
    public async Task Overpayment_reducing_the_term_ends_the_loan_sooner()
    {
        var loan = await _api.ActiveLoanAsync();

        var receipt = await _api.PayAsync(loan.Id, TwoInstalments + 3_000m, option: OverpaymentOption.ReduceTerm);

        Assert.Equal((3_000m, OverpaymentOption.ReduceTerm), (receipt.Payment.CapitalPrepaid, receipt.Payment.OverpaymentOption!.Value));
        Assert.Equal((TestApi.Instalment, new DateOnly(2026, 10, 10), 7, 7_098.16m), (receipt.InstalmentAmount, receipt.MaturityDate!.Value, receipt.InstalmentsRemaining, receipt.CapitalOutstanding));
        var schedule = await _api.ScheduleAsync(loan.Id);
        Assert.Equal(9, schedule.Instalments.Count);
        Assert.Equal((70.98m, 995.21m), (schedule.Instalments[2].Interest, schedule.Instalments[2].Principal));
        Assert.Equal(985.39m, schedule.Instalments[^1].Total);
    }

    [Fact]
    public async Task Overpayment_reducing_the_instalment_keeps_the_term()
    {
        var loan = await _api.ActiveLoanAsync();

        var receipt = await _api.PayAsync(loan.Id, TwoInstalments + 3_000m, option: OverpaymentOption.ReduceInstalment);

        Assert.Equal((new DateOnly(2027, 1, 10), 10), (receipt.MaturityDate!.Value, receipt.InstalmentsRemaining));
        Assert.InRange(receipt.InstalmentAmount, 740m, 760m);
        var schedule = await _api.ScheduleAsync(loan.Id);
        Assert.All(schedule.Instalments.Skip(2).SkipLast(1), i => Assert.Equal(receipt.InstalmentAmount, i.Total));
    }

    [Fact]
    public async Task Overpayment_without_an_option_reduces_the_term()
    {
        var loan = await _api.ActiveLoanAsync();

        var receipt = await _api.PayAsync(loan.Id, TwoInstalments + 500m);

        Assert.Equal(OverpaymentOption.ReduceTerm, receipt.Payment.OverpaymentOption);
        Assert.Equal(TestApi.Instalment, receipt.InstalmentAmount);
    }

    [Fact]
    public async Task Paying_the_settlement_quote_settles_the_loan()
    {
        var loan = await _api.ActiveLoanAsync();
        var quote = await _api.QuoteAsync(loan.Id);

        var receipt = await _api.PayAsync(loan.Id, quote.SettlementAmount, reference: "SETTLE");

        Assert.True(receipt.Payment.IsSettlement);
        Assert.Equal((LoanStatus.Settled, 0m, 0), (receipt.LoanStatus, receipt.CapitalOutstanding, receipt.InstalmentsRemaining));
        var settled = await _api.GetLoanAsync(loan.Id);
        Assert.Equal((TestApi.Today, TestApi.Today), (settled.SettledOn!.Value, settled.MaturityDate!.Value));
        Assert.Equal(quote.SettlementAmount, settled.Balance!.TotalPaid);
        Assert.Equal(3, (await _api.ScheduleAsync(loan.Id)).Instalments.Count);
    }

    [Fact]
    public async Task Paying_more_than_the_settlement_amount_is_refused()
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.PostPaymentAsync(loan.Id, 12_250.09m)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("payment_exceeds_settlement", problem.Code());
        Assert.Equal("The payment of 12250.09 is more than the 12250.08 needed to settle the loan on 2026-03-16.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Overpayment_that_repays_all_the_capital_but_not_the_interest_is_refused()
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.PostPaymentAsync(loan.Id, 12_240.54m)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("overpayment_covers_capital", problem.Code());
    }

    [Theory]
    [InlineData("2026-03-17", "payment_in_future")]
    [InlineData("2026-01-09", "payment_before_start")]
    public async Task Payment_dates_are_checked(string date, string code)
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.PostPaymentAsync(loan.Id, 100m, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal(code, problem.Code());
    }

    [Fact]
    public async Task Payments_are_recorded_in_date_order()
    {
        var loan = await _api.ActiveLoanAsync();
        await _api.PayAsync(loan.Id, 100m, TestApi.SecondDue);

        var problem = await (await _api.PostPaymentAsync(loan.Id, 100m, TestApi.FirstDue)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("payment_out_of_order", problem.Code());
    }

    [Fact]
    public async Task Draft_loan_takes_no_payments()
    {
        var draft = await _api.DraftAsync();

        Assert.Equal("loan_not_active", (await (await _api.PostPaymentAsync(draft.Id, 100m)).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Reference_cannot_be_recorded_twice_for_a_loan()
    {
        var loan = await _api.ActiveLoanAsync();
        var other = await _api.ActiveLoanAsync();
        await _api.PayAsync(loan.Id, 100m, reference: "BANK-77");

        var duplicate = await _api.PostPaymentAsync(loan.Id, 100m, reference: " BANK-77 ");
        var otherLoan = await _api.PostPaymentAsync(other.Id, 100m, reference: "BANK-77");

        var problem = await duplicate.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Contains("BANK-77", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        await otherLoan.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Payment_needs_an_amount()
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.Client.PostJsonAsync($"/api/loans/{loan.Id}/payments", new { reference = "X" })).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], problem.FieldErrors("amount"));
    }

    [Fact]
    public async Task Payments_are_listed_newest_first_and_filtered_by_date()
    {
        var loan = await _api.ActiveLoanAsync();
        var first = await _api.PayAsync(loan.Id, 100m, TestApi.FirstDue);
        var second = await _api.PayAsync(loan.Id, 200m, TestApi.SecondDue);
        var third = await _api.PayAsync(loan.Id, 300m);

        var all = await _api.Client.GetOkAsync<PagedResult<PaymentDto>>($"/api/loans/{loan.Id}/payments");
        var march = await _api.Client.GetOkAsync<PagedResult<PaymentDto>>($"/api/loans/{loan.Id}/payments?from=2026-03-01&to=2026-03-10");

        Assert.Equal([third.Payment.Id, second.Payment.Id, first.Payment.Id], all.Items.Select(p => p.Id));
        Assert.Equal(second.Payment.Id, Assert.Single(march.Items).Id);
        var read = await _api.Client.GetOkAsync<PaymentDto>($"/api/loans/{loan.Id}/payments/{second.Payment.Id}");
        Assert.Equal(second.Payment.Allocations, read.Allocations);
        Assert.Equal(second.Payment with { Allocations = [] }, read with { Allocations = [] });
    }

    [Fact]
    public async Task Payment_is_only_found_under_its_own_loan()
    {
        var loan = await _api.ActiveLoanAsync();
        var other = await _api.ActiveLoanAsync();
        var payment = await _api.PayAsync(loan.Id, 100m);

        await (await _api.Client.GetAsync($"/api/loans/{other.Id}/payments/{payment.Payment.Id}")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync("/api/loans/999999/payments")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.PostPaymentAsync(999999, 100m)).ProblemAsync(HttpStatusCode.NotFound);
    }
}
