using System.Net;
using LoanDesk.Domain.Loans;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

public class QuoteAndStatementApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Quote_today_adds_overdue_amounts_capital_and_interest_so_far()
    {
        var loan = await _api.ActiveLoanAsync();

        var quote = await _api.QuoteAsync(loan.Id);

        Assert.Equal((TestApi.Today, 230.54m, 1_901.84m, 10_098.16m, 19.54m), (quote.AsOf, quote.InterestDue, quote.CapitalDue, quote.CapitalNotYetDue, quote.AccruedInterest));
        Assert.Equal(12_250.08m, quote.SettlementAmount);
        Assert.True(quote.InterestWaived > 400m);
    }

    [Fact]
    public async Task Quote_for_a_later_date_accrues_more_interest()
    {
        var loan = await _api.ActiveLoanAsync();

        var endOfMonth = await _api.QuoteAsync(loan.Id, new DateOnly(2026, 3, 31));
        var nextDueDate = await _api.QuoteAsync(loan.Id, new DateOnly(2026, 4, 10));

        Assert.Equal((68.41m, 12_298.95m), (endOfMonth.AccruedInterest, endOfMonth.SettlementAmount));
        Assert.Equal((331.52m, 2_867.05m, 9_132.95m, 0m), (nextDueDate.InterestDue, nextDueDate.CapitalDue, nextDueDate.CapitalNotYetDue, nextDueDate.AccruedInterest));
    }

    [Fact]
    public async Task Quote_date_must_be_within_ninety_days_from_today()
    {
        var loan = await _api.ActiveLoanAsync();

        var past = await (await _api.Client.GetAsync($"/api/loans/{loan.Id}/settlement-quote?asOf=2026-03-15")).ProblemAsync(HttpStatusCode.BadRequest);
        var far = await (await _api.Client.GetAsync($"/api/loans/{loan.Id}/settlement-quote?asOf=2026-06-15")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be between 2026-03-16 and 2026-06-14."], past.FieldErrors("asOf"));
        Assert.NotEmpty(far.FieldErrors("asOf"));
    }

    [Fact]
    public async Task Draft_loan_has_no_quote_or_statement()
    {
        var draft = await _api.DraftAsync();

        Assert.Equal("loan_not_active", (await (await _api.Client.GetAsync($"/api/loans/{draft.Id}/settlement-quote")).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("loan_not_activated", (await (await _api.Client.GetAsync($"/api/loans/{draft.Id}/statement")).ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task Statement_shows_payout_interest_and_payments_with_the_balance()
    {
        var loan = await _api.ActiveLoanAsync();
        await _api.PayAsync(loan.Id, TestApi.Instalment, TestApi.FirstDue, "P-1");
        await _api.PayAsync(loan.Id, TestApi.Instalment, TestApi.SecondDue);

        var statement = await _api.StatementAsync(loan.Id);

        Assert.Equal(
            [
                (StatementLineKind.Disbursement, 12_000m, 0m, 12_000m),
                (StatementLineKind.Interest, 120m, 0m, 12_120m),
                (StatementLineKind.Payment, 0m, TestApi.Instalment, 11_053.81m),
                (StatementLineKind.Interest, 110.54m, 0m, 11_164.35m),
                (StatementLineKind.Payment, 0m, TestApi.Instalment, 10_098.16m),
            ],
            statement.Lines.Select(l => (l.Kind, l.Debit, l.Credit, l.Balance)));
        Assert.Equal((TestApi.LoanStart, TestApi.Today, 0m, 10_098.16m), (statement.From, statement.To, statement.OpeningBalance, statement.ClosingBalance));
        Assert.Equal(new StatementTotals(12_000m, 230.54m, 2_132.38m), statement.Totals);
        Assert.Equal("Payment P-1 (interest 120.00, capital 946.19)", statement.Lines[2].Description);
    }

    [Fact]
    public async Task Statement_range_gives_opening_and_closing_balances()
    {
        var loan = await _api.ActiveLoanAsync();
        await _api.PayAsync(loan.Id, TestApi.Instalment, TestApi.FirstDue);
        await _api.PayAsync(loan.Id, TestApi.Instalment, TestApi.SecondDue);

        var march = await _api.StatementAsync(loan.Id, "from=2026-03-01");
        var february = await _api.StatementAsync(loan.Id, "to=2026-02-28");

        Assert.Equal((11_053.81m, 10_098.16m, 2), (march.OpeningBalance, march.ClosingBalance, march.Lines.Count));
        Assert.Equal((0m, 11_053.81m, 3), (february.OpeningBalance, february.ClosingBalance, february.Lines.Count));
    }

    [Fact]
    public async Task Unpaid_loan_statement_owes_the_interest_charged_so_far()
    {
        var loan = await _api.ActiveLoanAsync();

        var statement = await _api.StatementAsync(loan.Id);

        Assert.Equal(12_230.54m, statement.ClosingBalance);
        Assert.Equal(0m, statement.Totals.Paid);
    }

    [Fact]
    public async Task Settled_loan_statement_ends_at_zero()
    {
        var loan = await _api.ActiveLoanAsync();
        var quote = await _api.QuoteAsync(loan.Id);
        await _api.PayAsync(loan.Id, quote.SettlementAmount);

        var statement = await _api.StatementAsync(loan.Id);

        Assert.Equal((LoanStatus.Settled, 0m), (statement.Status, statement.ClosingBalance));
        Assert.StartsWith("Early settlement", statement.Lines[^1].Description, StringComparison.Ordinal);
        Assert.Equal((StatementLineKind.Interest, 19.54m), (statement.Lines[^2].Kind, statement.Lines[^2].Debit));
    }

    [Fact]
    public async Task Statement_cannot_end_in_the_future()
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.Client.GetAsync($"/api/loans/{loan.Id}/statement?to=2026-03-17")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be on or before 2026-03-16."], problem.FieldErrors("to"));
    }
}
