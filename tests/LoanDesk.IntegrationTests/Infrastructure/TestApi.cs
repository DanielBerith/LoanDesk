using System.Globalization;
using System.Net;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Loans;
using LoanDesk.Application.Payments;
using LoanDesk.Application.Servicing;
using LoanDesk.Domain.Loans;

namespace LoanDesk.IntegrationTests.Infrastructure;

/// <summary>Shortcuts for setting up borrowers, loans and payments through the HTTP API.</summary>
public sealed class TestApi(HttpClient client)
{
    /// <summary>Default loan start: the first two instalments (10 February and 10 March) have fallen due by the test date.</summary>
    public static readonly DateOnly LoanStart = new(2026, 1, 10);
    public static readonly DateOnly FirstDue = new(2026, 2, 10);
    public static readonly DateOnly SecondDue = new(2026, 3, 10);
    public static readonly DateOnly Today = new(2026, 3, 16);

    /// <summary>The instalment of 12,000 at 12% over 12 months.</summary>
    public const decimal Instalment = 1_066.19m;

    public HttpClient Client { get; } = client;

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async Task<BorrowerDto> CreateBorrowerAsync()
    {
        var number = UniqueCode("B");
        var response = await Client.PostJsonAsync("/api/borrowers", new CreateBorrowerRequest(number, $"Borrower {number}", $"{number.ToLowerInvariant()}@example.com"));
        return await response.ReadAsync<BorrowerDto>(HttpStatusCode.Created);
    }

    public Task<HttpResponseMessage> PostLoanAsync(int borrowerId, decimal principal = 12_000m, decimal rate = 12m, int term = 12, DateOnly? start = null) =>
        Client.PostJsonAsync("/api/loans", new CreateLoanRequest(borrowerId, principal, rate, term, start ?? LoanStart, "Sample purpose"));

    public async Task<LoanDto> DraftAsync(int? borrowerId = null, decimal principal = 12_000m, decimal rate = 12m, int term = 12, DateOnly? start = null)
    {
        borrowerId ??= (await CreateBorrowerAsync()).Id;
        return await (await PostLoanAsync(borrowerId.Value, principal, rate, term, start)).ReadAsync<LoanDto>(HttpStatusCode.Created);
    }

    /// <summary>An active loan; by default 12,000 at 12% over 12 months from 10 January 2026, nothing paid.</summary>
    public async Task<LoanDto> ActiveLoanAsync(int? borrowerId = null, decimal principal = 12_000m, decimal rate = 12m, int term = 12, DateOnly? start = null)
    {
        var draft = await DraftAsync(borrowerId, principal, rate, term, start);
        return await (await Client.PostAsync($"/api/loans/{draft.Id}/activate", null)).ReadAsync<LoanDto>();
    }

    public Task<HttpResponseMessage> PostPaymentAsync(int loanId, decimal amount, DateOnly? date = null, string? reference = null, OverpaymentOption? option = null) =>
        Client.PostJsonAsync($"/api/loans/{loanId}/payments", new RecordPaymentRequest(date, amount, reference, option));

    public async Task<PaymentReceiptDto> PayAsync(int loanId, decimal amount, DateOnly? date = null, string? reference = null, OverpaymentOption? option = null) =>
        await (await PostPaymentAsync(loanId, amount, date, reference, option)).ReadAsync<PaymentReceiptDto>(HttpStatusCode.Created);

    public Task<LoanDto> GetLoanAsync(int loanId) => Client.GetOkAsync<LoanDto>($"/api/loans/{loanId}");

    public Task<ScheduleDto> ScheduleAsync(int loanId) => Client.GetOkAsync<ScheduleDto>($"/api/loans/{loanId}/schedule");

    public Task<SettlementQuoteDto> QuoteAsync(int loanId, DateOnly? asOf = null) =>
        Client.GetOkAsync<SettlementQuoteDto>($"/api/loans/{loanId}/settlement-quote{(asOf is { } date ? $"?asOf={Date(date)}" : string.Empty)}");

    public Task<LoanStatementDto> StatementAsync(int loanId, string query = "") =>
        Client.GetOkAsync<LoanStatementDto>($"/api/loans/{loanId}/statement?{query}");

    public async Task<ServicingRunDto> RunServicingAsync() =>
        await (await Client.PostAsync("/api/servicing/run", null)).ReadAsync<ServicingRunDto>(HttpStatusCode.Created);
}
