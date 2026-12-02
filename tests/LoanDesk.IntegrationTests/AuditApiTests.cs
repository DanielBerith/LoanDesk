using System.Globalization;
using System.Net;
using LoanDesk.Application.Audit;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.Domain.Auditing;
using LoanDesk.Domain.Loans;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

public class AuditApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("auditor1");

    private Task<PagedResult<AuditEntryDto>> AuditAsync(string query) =>
        _api.Client.GetOkAsync<PagedResult<AuditEntryDto>>($"/api/audit?{query}");

    private async Task<int> CountAsync(string query) => (await AuditAsync($"{query}&pageSize=1")).TotalCount;

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task Every_status_change_of_a_loan_is_audited()
    {
        var loan = await _api.ActiveLoanAsync();
        var quote = await _api.QuoteAsync(loan.Id);
        await _api.PayAsync(loan.Id, quote.SettlementAmount);

        var entries = await AuditAsync($"entityType=Loan&entityId={Id(loan.Id)}");

        Assert.Contains("Loan created", entries.Items.Select(e => e.Summary));
        Assert.Contains("Status changed from Draft to Active", entries.Items.Select(e => e.Summary));
        Assert.Contains("Status changed from Active to Settled", entries.Items.Select(e => e.Summary));
        Assert.All(entries.Items, e => Assert.Equal("auditor1", e.Actor));
    }

    [Fact]
    public async Task Activation_audits_each_instalment()
    {
        var before = await CountAsync("entityType=Instalment&action=Created");

        await _api.ActiveLoanAsync(term: 6, principal: 6_000m);

        Assert.Equal(before + 6, await CountAsync("entityType=Instalment&action=Created"));
    }

    [Fact]
    public async Task Payment_is_audited_with_its_split()
    {
        var loan = await _api.ActiveLoanAsync();
        var receipt = await _api.PayAsync(loan.Id, 500m, reference: "AUD-1");

        var entry = Assert.Single((await AuditAsync($"entityType=Payment&entityId={Id(receipt.Payment.Id)}")).Items);

        Assert.Equal((AuditAction.Created, factory.Time.GetUtcNow()), (entry.Action, entry.OccurredAt));
        Assert.Equal(500m, entry.Changes.GetProperty("Amount").GetDecimal());
        Assert.Equal(120m, entry.Changes.GetProperty("InterestPaid").GetDecimal());
        Assert.Equal("AUD-1", entry.Changes.GetProperty("Reference").GetString());
    }

    [Fact]
    public async Task Shortened_schedule_audits_the_removed_instalments()
    {
        var loan = await _api.ActiveLoanAsync();
        var before = await CountAsync("entityType=Instalment&action=Deleted");

        await _api.PayAsync(loan.Id, 2_132.38m + 3_000m, option: OverpaymentOption.ReduceTerm);

        Assert.Equal(before + 3, await CountAsync("entityType=Instalment&action=Deleted"));
    }

    [Fact]
    public async Task Servicing_runs_are_audited()
    {
        var run = await _api.RunServicingAsync();

        var entry = Assert.Single((await AuditAsync($"entityType=ServicingRun&entityId={Id(run.Id)}")).Items);

        Assert.Equal("ServicingRun created", entry.Summary);
    }

    [Fact]
    public async Task Requests_without_an_actor_are_recorded_as_anonymous()
    {
        var client = factory.CreateClient();
        var number = TestApi.UniqueCode("B");
        var borrower = await (await client.PostJsonAsync("/api/borrowers", new CreateBorrowerRequest(number, "Borrower", $"{number}@example.com")))
            .ReadAsync<BorrowerDto>(HttpStatusCode.Created);

        Assert.Equal("anonymous", Assert.Single((await AuditAsync($"entityType=Borrower&entityId={Id(borrower.Id)}")).Items).Actor);
    }

    [Fact]
    public async Task Refused_requests_leave_no_audit_entries()
    {
        var loan = await _api.ActiveLoanAsync();
        var before = await CountAsync("action=Created");

        await _api.PostPaymentAsync(loan.Id, 50_000m);
        await _api.Client.PostAsync($"/api/loans/{loan.Id}/activate", null);

        Assert.Equal(before, await CountAsync("action=Created"));
    }
}
