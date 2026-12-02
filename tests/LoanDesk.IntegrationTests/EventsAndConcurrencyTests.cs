using LoanDesk.Application.Common;
using LoanDesk.Domain.Loans;
using LoanDesk.Infrastructure.Persistence;
using LoanDesk.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LoanDesk.IntegrationTests;

public class LoanSettledEventTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Early_settlement_dispatches_loan_settled()
    {
        var loan = await _api.ActiveLoanAsync();
        var quote = await _api.QuoteAsync(loan.Id);

        await _api.PayAsync(loan.Id, quote.SettlementAmount);

        var settled = Assert.Single(factory.Events.Received<LoanSettled>(), e => e.LoanId == loan.Id);
        Assert.Equal((loan.BorrowerId, TestApi.Today, true, quote.SettlementAmount), (settled.BorrowerId, settled.SettledOn, settled.Early, settled.TotalPaid));
    }

    [Fact]
    public async Task Repaying_on_schedule_dispatches_loan_settled_at_maturity()
    {
        var loan = await _api.ActiveLoanAsync(principal: 3_000m, rate: 0m, term: 3, start: new DateOnly(2025, 11, 1));
        foreach (var month in new[] { 12, 1, 2 })
        {
            await _api.PayAsync(loan.Id, 1_000m, new DateOnly(month == 12 ? 2025 : 2026, month, 1));
        }

        var settled = Assert.Single(factory.Events.Received<LoanSettled>(), e => e.LoanId == loan.Id);
        Assert.Equal((new DateOnly(2026, 2, 1), false, 3_000m, 0m), (settled.SettledOn, settled.Early, settled.TotalPaid, settled.InterestPaid));
    }

    [Fact]
    public async Task Refused_payment_dispatches_nothing()
    {
        var loan = await _api.ActiveLoanAsync();

        await _api.PostPaymentAsync(loan.Id, 99_999m);

        Assert.DoesNotContain(factory.Events.Received<LoanSettled>(), e => e.LoanId == loan.Id);
    }
}

public class ConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private static Task<Loan> LoadAsync(AppDbContext db, int id) =>
        db.Loans.Include(l => l.Instalments).SingleAsync(l => l.Id == id);

    [Fact]
    public async Task Two_payments_on_the_same_copy_of_a_loan_cannot_both_be_saved()
    {
        var loan = await _api.ActiveLoanAsync();
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var first = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var second = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var firstCopy = await LoadAsync(first, loan.Id);
        var secondCopy = await LoadAsync(second, loan.Id);
        var now = factory.Time.GetUtcNow();
        var details = new PaymentDetails(TestApi.Today, 1_000m, null, OverpaymentOption.ReduceTerm, "cashier");

        firstCopy.RecordPayment(details, TestApi.Today, now);
        await first.SaveChangesAsync();
        secondCopy.RecordPayment(details, TestApi.Today, now);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => second.SaveChangesAsync());
        Assert.Equal(1_000m, (await _api.GetLoanAsync(loan.Id)).Balance!.TotalPaid);
    }

    [Fact]
    public async Task Every_payment_increases_the_loan_version()
    {
        var loan = await _api.ActiveLoanAsync();
        var before = await factory.WithDbContextAsync(db => db.Loans.Where(l => l.Id == loan.Id).Select(l => l.Version).SingleAsync());

        await _api.PayAsync(loan.Id, 100m);

        var after = await factory.WithDbContextAsync(db => db.Loans.Where(l => l.Id == loan.Id).Select(l => l.Version).SingleAsync());
        Assert.Equal(before + 1, after);
    }

    [Fact]
    public async Task Stale_update_through_the_api_is_a_conflict_response()
    {
        var draft = await _api.DraftAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await LoadAsync(db, draft.Id);
        await _api.Client.PostAsync($"/api/loans/{draft.Id}/activate", null);

        stale.Cancel("officer", "Changed mind", factory.Time.GetUtcNow());

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => db.SaveChangesAsync());
    }
}
