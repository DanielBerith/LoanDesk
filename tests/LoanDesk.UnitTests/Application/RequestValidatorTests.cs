using LoanDesk.Application.Arrears;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.Application.Loans;
using LoanDesk.Application.Payments;
using LoanDesk.Application.Servicing;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;

namespace LoanDesk.UnitTests.Application;

public class RequestValidatorTests
{
    private static readonly DateOnly Today = TestData.Today;

    private static string[] Errors(ValidationResult result, string field) =>
        result.Errors.TryGetValue(field, out var messages) ? messages : [];

    private static CreateLoanRequest Loan(
        int? borrowerId = 1,
        decimal? principal = 10_000m,
        decimal? rate = 12m,
        int? term = 24,
        DateOnly? start = null,
        string? purpose = "Vehicle") =>
        new(borrowerId, principal, rate, term, start ?? Today, purpose);

    [Fact]
    public void Valid_borrower_passes()
    {
        Assert.True(BorrowerValidator.Validate(new CreateBorrowerRequest("B-001", "Borrower 001", "borrower1@example.com")).IsValid);
    }

    [Fact]
    public void Borrower_fields_are_checked()
    {
        var result = BorrowerValidator.Validate(new CreateBorrowerRequest("B 001", "", "not-an-email"));

        Assert.Equal(["Can only contain letters, digits and dashes."], Errors(result, "borrowerNumber"));
        Assert.Equal(["Required."], Errors(result, "displayName"));
        Assert.Equal(["Must be a valid email address."], Errors(result, "email"));
    }

    [Fact]
    public void Borrower_update_needs_name_and_email()
    {
        var result = BorrowerValidator.Validate(new UpdateBorrowerRequest(null, null));

        Assert.Equal(["Required."], Errors(result, "displayName"));
        Assert.Equal(["Required."], Errors(result, "email"));
    }

    [Fact]
    public void Borrower_search_is_bounded()
    {
        var result = BorrowerValidator.Validate(new BorrowerQuery(new string('x', 101), PageSize: 101));

        Assert.NotEmpty(Errors(result, "search"));
        Assert.Equal(["Must be between 1 and 100."], Errors(result, "pageSize"));
    }

    [Fact]
    public void Valid_loan_passes()
    {
        Assert.True(LoanValidator.Validate(Loan(), Today).IsValid);
    }

    [Fact]
    public void Missing_loan_fields_are_reported_together()
    {
        var result = LoanValidator.Validate(new CreateLoanRequest(null, null, null, null, null, null), Today);

        foreach (var field in new[] { "borrowerId", "principal", "annualInterestRate", "termMonths", "startDate" })
        {
            Assert.Equal(["Required."], Errors(result, field));
        }
    }

    [Theory]
    [InlineData(0, "Must be greater than 0.")]
    [InlineData(10000000.01, "Must be at most 10000000.")]
    [InlineData(100.001, "Can have at most 2 decimals.")]
    public void Principal_is_checked(decimal principal, string message)
    {
        Assert.Contains(message, Errors(LoanValidator.Validate(Loan(principal: principal, term: 1), Today), "principal"));
    }

    [Theory]
    [InlineData(-1, "Must be at least 0.")]
    [InlineData(100.5, "Must be at most 100.")]
    [InlineData(5.12345, "Can have at most 4 decimals.")]
    public void Interest_rate_is_checked(decimal rate, string message)
    {
        Assert.Equal([message], Errors(LoanValidator.Validate(Loan(rate: rate), Today), "annualInterestRate"));
    }

    [Fact]
    public void Zero_interest_is_allowed()
    {
        Assert.Empty(Errors(LoanValidator.Validate(Loan(rate: 0m), Today), "annualInterestRate"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(481)]
    public void Term_is_checked(int term)
    {
        Assert.Equal(["Must be between 1 and 480."], Errors(LoanValidator.Validate(Loan(term: term), Today), "termMonths"));
    }

    [Fact]
    public void Principal_must_cover_one_per_month()
    {
        Assert.Equal(["Must be at least 1.00 per month of the term."], Errors(LoanValidator.Validate(Loan(principal: 100m, term: 120), Today), "principal"));
    }

    [Fact]
    public void Start_date_can_be_at_most_a_year_ahead()
    {
        var result = LoanValidator.Validate(Loan(start: Today.AddDays(367)), Today);

        Assert.Equal(["Must be on or before 2027-03-17."], Errors(result, "startDate"));
        Assert.True(LoanValidator.Validate(Loan(start: Today.AddDays(366)), Today).IsValid);
    }

    [Fact]
    public void Purpose_is_bounded()
    {
        Assert.NotEmpty(Errors(LoanValidator.Validate(Loan(purpose: new string('p', 201)), Today), "purpose"));
    }

    [Fact]
    public void Update_and_preview_use_the_same_rules()
    {
        var update = LoanValidator.Validate(new UpdateLoanRequest(0m, 12m, 12, Today, null), Today);
        var preview = LoanValidator.Validate(new SchedulePreviewQuery(1_000m, 12m, null, Today), Today);

        Assert.NotEmpty(Errors(update, "principal"));
        Assert.Equal(["Required."], Errors(preview, "termMonths"));
    }

    [Fact]
    public void Cancel_needs_a_reason()
    {
        Assert.Equal(["Required."], Errors(LoanValidator.Validate(new CancelLoanRequest(" ")), "reason"));
    }

    [Fact]
    public void Loan_query_ranges_are_checked()
    {
        var result = LoanValidator.Validate(new LoanQuery(
            BorrowerId: 0,
            Status: (LoanStatus)42,
            StartedFrom: Today,
            StartedTo: Today.AddDays(-1),
            MinPrincipal: 500m,
            MaxPrincipal: 100m));

        Assert.Equal(["Must be a positive number."], Errors(result, "borrowerId"));
        Assert.NotEmpty(Errors(result, "status"));
        Assert.Equal(["Must be on or after startedFrom."], Errors(result, "startedTo"));
        Assert.Equal(["Must be at least minPrincipal."], Errors(result, "maxPrincipal"));
    }

    [Fact]
    public void Payment_needs_a_positive_amount_in_cents()
    {
        Assert.Equal(["Required."], Errors(PaymentValidator.Validate(new RecordPaymentRequest(null, null, null, null)), "amount"));
        Assert.Equal(["Must be greater than 0."], Errors(PaymentValidator.Validate(new RecordPaymentRequest(null, 0m, null, null)), "amount"));
        Assert.Equal(["Can have at most 2 decimals."], Errors(PaymentValidator.Validate(new RecordPaymentRequest(null, 1.001m, null, null)), "amount"));
    }

    [Fact]
    public void Payment_reference_date_and_option_are_checked()
    {
        var result = PaymentValidator.Validate(new RecordPaymentRequest(new DateOnly(1999, 12, 31), 10m, new string('r', 51), (OverpaymentOption)7));

        Assert.NotEmpty(Errors(result, "paymentDate"));
        Assert.Equal(["Must be at most 50 characters."], Errors(result, "reference"));
        Assert.Equal(["Must be one of: ReduceTerm, ReduceInstalment."], Errors(result, "overpaymentOption"));
    }

    [Fact]
    public void Settlement_quote_date_is_today_or_up_to_ninety_days_ahead()
    {
        Assert.True(PaymentValidator.Validate(new SettlementQuoteQuery(Today.AddDays(90)), Today).IsValid);
        Assert.Equal(
            ["Must be between 2026-03-16 and 2026-06-14."],
            Errors(PaymentValidator.Validate(new SettlementQuoteQuery(Today.AddDays(-1)), Today), "asOf"));
        Assert.NotEmpty(Errors(PaymentValidator.Validate(new SettlementQuoteQuery(Today.AddDays(91)), Today), "asOf"));
    }

    [Fact]
    public void Statement_cannot_end_in_the_future()
    {
        var result = PaymentValidator.Validate(new StatementQuery(Today.AddDays(-10), Today.AddDays(1)), Today);

        Assert.Equal(["Must be on or before 2026-03-16."], Errors(result, "to"));
        Assert.Equal(["Must be on or after from."], Errors(PaymentValidator.Validate(new StatementQuery(Today, Today.AddDays(-1)), Today), "to"));
    }

    [Fact]
    public void Arrears_query_is_checked()
    {
        var result = ArrearsService.Validate(new ArrearsQuery(Today.AddDays(-1), 0, (ArrearsBucket)9, -1), Today);

        Assert.NotEmpty(Errors(result, "asOf"));
        Assert.NotEmpty(Errors(result, "minDaysInArrears"));
        Assert.NotEmpty(Errors(result, "bucket"));
        Assert.NotEmpty(Errors(result, "borrowerId"));
        Assert.True(ArrearsService.Validate(new ArrearsQuery(Today.AddDays(366), 30, ArrearsBucket.Over90Days), Today).IsValid);
    }

    [Fact]
    public void Servicing_run_query_is_checked()
    {
        var result = ServicingService.Validate(new ServicingRunQuery(Today, Today.AddDays(-1), (ServicingTrigger)5, Page: 0));

        Assert.NotEmpty(Errors(result, "to"));
        Assert.NotEmpty(Errors(result, "trigger"));
        Assert.NotEmpty(Errors(result, "page"));
    }

    [Fact]
    public void Payment_list_range_is_checked()
    {
        Assert.NotEmpty(Errors(PaymentValidator.Validate(new PaymentQuery(Today, Today.AddDays(-1))), "to"));
    }
}
