using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

/// <summary>How capital paid on top of everything due is used.</summary>
public enum OverpaymentOption
{
    /// <summary>Keep the instalment amount and finish the loan sooner.</summary>
    ReduceTerm,

    /// <summary>Keep the remaining number of instalments and lower the instalment amount.</summary>
    ReduceInstalment,
}

public sealed record InstalmentAllocation(int InstalmentNumber, decimal Interest, decimal Principal)
{
    public decimal Total => Interest + Principal;
}

/// <summary>How a payment is split. <see cref="Settlement"/> is set when the payment repays the loan early.</summary>
public sealed record PaymentPlan(
    IReadOnlyList<InstalmentAllocation> Allocations,
    decimal CapitalPrepaid,
    SettlementQuote? Settlement)
{
    public decimal InterestPaid => Allocations.Sum(a => a.Interest);

    public decimal InstalmentPrincipalPaid => Allocations.Sum(a => a.Principal);

    public decimal CapitalPaid => InstalmentPrincipalPaid + CapitalPrepaid;

    public decimal Total => InterestPaid + CapitalPaid;

    public bool IsSettlement => Settlement is not null;
}

/// <summary>
/// Splits a payment over the instalments that are due on the payment date, oldest instalment first,
/// paying each instalment's interest before its capital. What is left after everything due is paid is
/// an overpayment: it either repays the loan in full (when it matches the settlement amount) or
/// reduces the capital not yet due.
/// </summary>
public static class PaymentAllocator
{
    public static PaymentPlan Plan(IReadOnlyCollection<InstalmentPosition> instalments, DateOnly loanStart, decimal amount, DateOnly paymentDate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        var remaining = amount;
        var allocations = new List<InstalmentAllocation>();
        foreach (var instalment in instalments.Where(i => i.DueDate <= paymentDate && !i.IsPaid).OrderBy(i => i.Number))
        {
            if (remaining == 0m)
            {
                break;
            }

            var interest = Math.Min(remaining, instalment.InterestOutstanding);
            remaining -= interest;
            var principal = Math.Min(remaining, instalment.PrincipalOutstanding);
            remaining -= principal;
            allocations.Add(new InstalmentAllocation(instalment.Number, interest, principal));
        }

        if (remaining == 0m)
        {
            return new PaymentPlan(allocations, 0m, null);
        }

        var quote = SettlementCalculator.Quote(instalments, loanStart, paymentDate);
        var settlementTotal = amount - remaining + quote.AmountNotYetDue;
        if (remaining == quote.AmountNotYetDue && quote.CurrentInstalmentNumber is { } current)
        {
            allocations.Add(new InstalmentAllocation(current, quote.AccruedInterest, quote.CapitalNotYetDue));
            return new PaymentPlan(allocations, 0m, quote);
        }

        if (remaining > quote.AmountNotYetDue)
        {
            throw new BusinessRuleException(
                "payment_exceeds_settlement",
                $"The payment of {Money.Format(amount)} is more than the {Money.Format(settlementTotal)} needed to settle the loan on {paymentDate:yyyy-MM-dd}.");
        }

        if (remaining >= quote.CapitalNotYetDue)
        {
            throw new BusinessRuleException(
                "overpayment_covers_capital",
                $"The overpayment of {Money.Format(remaining)} repays all the capital but not the {Money.Format(quote.AccruedInterest)} interest "
                + $"accrued this month. Pay {Money.Format(settlementTotal)} to settle the loan on {paymentDate:yyyy-MM-dd}.");
        }

        return new PaymentPlan(allocations, remaining, null);
    }
}
