using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.Application.Loans;
using LoanDesk.Application.Payments;
using LoanDesk.Application.Servicing;
using LoanDesk.Domain.Loans;
using LoanDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Infrastructure.Seeding;

/// <summary>
/// Loads sample data into an empty database, with dates relative to today, so that every case is
/// present: a loan that is up to date, a part-paid loan in arrears, a loan more than 90 days behind,
/// overpayments that shorten the term and that lower the instalment, an early settlement, a loan
/// repaid at maturity, a draft, a cancelled loan and an inactive borrower.
/// </summary>
public sealed class DataSeeder(
    AppDbContext db,
    BorrowerService borrowers,
    LoanService loans,
    PaymentService payments,
    ServicingService servicing,
    TimeProvider timeProvider)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.Borrowers.AnyAsync(cancellationToken))
        {
            return;
        }

        var today = timeProvider.Today();
        var ids = new List<int>();
        for (var n = 1; n <= 5; n++)
        {
            var borrower = await borrowers.CreateAsync(
                new CreateBorrowerRequest($"B{n:000}", $"Borrower {n:000}", $"borrower{n}@example.com"),
                cancellationToken);
            ids.Add(borrower.Id);
        }

        var upToDate = await ActiveLoanAsync(ids[0], 12_000m, 10m, 24, today.AddMonths(-6), "Vehicle", cancellationToken);
        await PayInstalmentsDueBeforeAsync(upToDate, today, cancellationToken);

        var partPaid = await ActiveLoanAsync(ids[1], 5_000m, 15m, 12, today.AddMonths(-5), "Home repairs", cancellationToken);
        await PayInstalmentsAsync(partPaid, 1, 2, cancellationToken);
        await PayAsync(partPaid.Id, partPaid.StartDate.AddMonths(3), 100m, null, cancellationToken);

        var farBehind = await ActiveLoanAsync(ids[2], 20_000m, 8m, 36, today.AddMonths(-8), "Equipment", cancellationToken);
        await PayInstalmentsAsync(farBehind, 1, 3, cancellationToken);

        var shorterTerm = await ActiveLoanAsync(ids[0], 10_000m, 12m, 24, today.AddMonths(-4), "Studies", cancellationToken);
        await PayInstalmentsAsync(shorterTerm, 1, 1, cancellationToken);
        await PayInstalmentPlusAsync(shorterTerm, 2, 2_000m, OverpaymentOption.ReduceTerm, cancellationToken);
        await PayInstalmentsDueBeforeAsync(shorterTerm, today, cancellationToken);

        var lowerInstalment = await ActiveLoanAsync(ids[1], 8_000m, 9m, 18, today.AddMonths(-4), "Furniture", cancellationToken);
        await PayInstalmentsAsync(lowerInstalment, 1, 1, cancellationToken);
        await PayInstalmentPlusAsync(lowerInstalment, 2, 1_000m, OverpaymentOption.ReduceInstalment, cancellationToken);
        await PayInstalmentsDueBeforeAsync(lowerInstalment, today, cancellationToken);

        var settledEarly = await ActiveLoanAsync(ids[3], 3_000m, 12m, 12, today.AddMonths(-4), "Travel", cancellationToken);
        await PayInstalmentsAsync(settledEarly, 1, 3, cancellationToken);
        var settlementDate = settledEarly.StartDate.AddMonths(3).AddDays(10);
        var loanToSettle = await db.Loans.AsNoTracking().Include(l => l.Instalments).SingleAsync(l => l.Id == settledEarly.Id, cancellationToken);
        var quote = loanToSettle.QuoteSettlement(settlementDate);
        await PayAsync(settledEarly.Id, settlementDate, quote.Total, "SETTLE-1", cancellationToken);

        var repaid = await ActiveLoanAsync(ids[2], 1_200m, 0m, 6, today.AddMonths(-7), "Interest-free advance", cancellationToken);
        await PayInstalmentsAsync(repaid, 1, 6, cancellationToken);

        await loans.CreateAsync(new CreateLoanRequest(ids[3], 15_000m, 11m, 48, today.AddDays(14), "Business expansion"), cancellationToken);

        var withdrawn = await loans.CreateAsync(new CreateLoanRequest(ids[0], 2_500m, 14m, 12, today.AddDays(7), "Appliances"), cancellationToken);
        await loans.CancelAsync(withdrawn.Id, new CancelLoanRequest("Borrower withdrew the application"), cancellationToken);

        await borrowers.DeactivateAsync(ids[4], cancellationToken);
        await servicing.RunAsync(cancellationToken);
    }

    private async Task<LoanDto> ActiveLoanAsync(int borrowerId, decimal principal, decimal rate, int term, DateOnly start, string purpose, CancellationToken cancellationToken)
    {
        var draft = await loans.CreateAsync(new CreateLoanRequest(borrowerId, principal, rate, term, start, purpose), cancellationToken);
        return await loans.ActivateAsync(draft.Id, cancellationToken);
    }

    /// <summary>Pays instalments <paramref name="first"/> to <paramref name="last"/> in full on their due dates.</summary>
    private async Task PayInstalmentsAsync(LoanDto loan, int first, int last, CancellationToken cancellationToken)
    {
        var schedule = await loans.ScheduleAsync(loan.Id, cancellationToken);
        foreach (var instalment in schedule.Instalments.Where(i => i.Number >= first && i.Number <= last))
        {
            await PayAsync(loan.Id, instalment.DueDate, instalment.Outstanding, null, cancellationToken);
        }
    }

    private async Task PayInstalmentsDueBeforeAsync(LoanDto loan, DateOnly today, CancellationToken cancellationToken)
    {
        var schedule = await loans.ScheduleAsync(loan.Id, cancellationToken);
        var unpaid = schedule.Instalments.Where(i => i.Outstanding > 0m && i.DueDate < today).Select(i => i.Number).ToList();
        if (unpaid.Count > 0)
        {
            await PayInstalmentsAsync(loan, unpaid.Min(), unpaid.Max(), cancellationToken);
        }
    }

    /// <summary>Pays an instalment on its due date together with an overpayment.</summary>
    private async Task PayInstalmentPlusAsync(LoanDto loan, int number, decimal extra, OverpaymentOption option, CancellationToken cancellationToken)
    {
        var instalment = (await loans.ScheduleAsync(loan.Id, cancellationToken)).Instalments.Single(i => i.Number == number);
        await payments.RecordAsync(
            loan.Id,
            new RecordPaymentRequest(instalment.DueDate, instalment.Outstanding + extra, $"OVERPAY-{loan.Id}", option),
            cancellationToken);
    }

    private Task PayAsync(int loanId, DateOnly date, decimal amount, string? reference, CancellationToken cancellationToken) =>
        payments.RecordAsync(loanId, new RecordPaymentRequest(date, amount, reference, null), cancellationToken);
}
