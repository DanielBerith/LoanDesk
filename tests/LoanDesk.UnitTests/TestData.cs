using System.Reflection;
using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.UnitTests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 3, 16);
    public static readonly DateOnly Start = new(2025, 1, 15);

    public static T WithId<T>(T entity, int id)
        where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id), BindingFlags.Instance | BindingFlags.Public)!.SetValue(entity, id);
        return entity;
    }

    public static Borrower Borrower(int id = 1, bool active = true)
    {
        var borrower = WithId(new Borrower($"B{id:000}", $"Borrower {id:000}", $"borrower{id}@example.com", Now), id);
        if (!active)
        {
            borrower.Deactivate(openLoans: 0);
        }

        return borrower;
    }

    public static LoanTerms Terms(decimal principal = 12_000m, decimal rate = 12m, int term = 12, DateOnly? start = null) =>
        LoanTerms.Create(principal, rate, term, start ?? Start);

    public static Loan Draft(decimal principal = 12_000m, decimal rate = 12m, int term = 12, DateOnly? start = null, int id = 1) =>
        WithId(new Loan(1, Terms(principal, rate, term, start), "Sample purpose", "officer1", Now), id);

    /// <summary>A loan of 12,000 at 12% over 12 months from 15 January 2025, activated and with no payments.</summary>
    public static Loan Active(decimal principal = 12_000m, decimal rate = 12m, int term = 12, DateOnly? start = null, int id = 1)
    {
        var loan = Draft(principal, rate, term, start, id);
        loan.Activate("officer1", Today, Now);
        return loan;
    }

    public static Payment Pay(Loan loan, DateOnly date, decimal amount, OverpaymentOption option = OverpaymentOption.ReduceTerm, string? reference = null) =>
        loan.RecordPayment(new PaymentDetails(date, amount, reference, option, "cashier1"), Today, Now);

    /// <summary>Pays instalments up to and including <paramref name="last"/> in full on their due dates.</summary>
    public static void PayInstalments(Loan loan, int last)
    {
        foreach (var instalment in loan.Positions.Where(p => p.Number <= last && !p.IsPaid))
        {
            Pay(loan, instalment.DueDate, instalment.Outstanding);
        }
    }

    public static InstalmentPosition Position(int number, DateOnly dueDate, decimal principal, decimal interest, decimal principalPaid = 0m, decimal interestPaid = 0m) =>
        new(number, dueDate, principal, interest, principalPaid, interestPaid);
}
