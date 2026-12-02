using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

public enum StatementLineKind
{
    Disbursement,
    Interest,
    Payment,
}

public sealed record StatementPayment(
    int PaymentId,
    DateOnly PaymentDate,
    decimal Amount,
    decimal InterestPaid,
    decimal CapitalPaid,
    decimal CapitalPrepaid,
    bool IsSettlement,
    string? Reference);

public sealed record StatementLine(
    DateOnly Date,
    StatementLineKind Kind,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal Balance,
    int? InstalmentNumber,
    int? PaymentId);

public sealed record StatementTotals(decimal Disbursed, decimal InterestCharged, decimal Paid);

public sealed record LoanStatement(
    DateOnly From,
    DateOnly To,
    decimal OpeningBalance,
    decimal ClosingBalance,
    IReadOnlyList<StatementLine> Lines,
    StatementTotals Totals);

/// <summary>
/// Builds a loan statement: the amount lent on the start date, the interest of each instalment on its
/// due date, and every payment, with the balance owed after each line.
/// </summary>
public static class LoanStatementBuilder
{
    public static LoanStatement Build(
        decimal principal,
        DateOnly startDate,
        IEnumerable<InstalmentPosition> instalments,
        IEnumerable<StatementPayment> payments,
        DateOnly from,
        DateOnly to)
    {
        if (to < from)
        {
            throw new ArgumentException("The statement cannot end before it starts.", nameof(to));
        }

        var movements = new List<Movement>
        {
            new(startDate, StatementLineKind.Disbursement, 0, "Loan paid out", principal, 0m, null, null),
        };
        movements.AddRange(instalments
            .Where(i => i.InterestDue > 0m && i.DueDate <= to)
            .Select(i => new Movement(i.DueDate, StatementLineKind.Interest, i.Number, $"Interest on instalment {i.Number}", i.InterestDue, 0m, i.Number, null)));
        movements.AddRange(payments
            .Where(p => p.PaymentDate <= to)
            .Select(p => new Movement(p.PaymentDate, StatementLineKind.Payment, p.PaymentId, Describe(p), 0m, p.Amount, null, p.PaymentId)));

        var opening = 0m;
        var balance = 0m;
        var lines = new List<StatementLine>();
        foreach (var movement in movements.OrderBy(m => m.Date).ThenBy(m => m.Kind).ThenBy(m => m.Order))
        {
            balance += movement.Debit - movement.Credit;
            if (movement.Date < from)
            {
                opening = balance;
                continue;
            }

            lines.Add(new StatementLine(movement.Date, movement.Kind, movement.Description, movement.Debit, movement.Credit, balance, movement.InstalmentNumber, movement.PaymentId));
        }

        var totals = new StatementTotals(
            lines.Where(l => l.Kind == StatementLineKind.Disbursement).Sum(l => l.Debit),
            lines.Where(l => l.Kind == StatementLineKind.Interest).Sum(l => l.Debit),
            lines.Sum(l => l.Credit));
        return new LoanStatement(from, to, opening, balance, lines, totals);
    }

    public static string Describe(StatementPayment payment)
    {
        var label = payment.IsSettlement ? "Early settlement" : "Payment";
        if (payment.Reference is not null)
        {
            label += $" {payment.Reference}";
        }

        var split = $"interest {Money.Format(payment.InterestPaid)}, capital {Money.Format(payment.CapitalPaid)}";
        if (payment.CapitalPrepaid > 0m)
        {
            split += $", overpayment {Money.Format(payment.CapitalPrepaid)}";
        }

        return $"{label} ({split})";
    }

    private sealed record Movement(
        DateOnly Date,
        StatementLineKind Kind,
        int Order,
        string Description,
        decimal Debit,
        decimal Credit,
        int? InstalmentNumber,
        int? PaymentId);
}
