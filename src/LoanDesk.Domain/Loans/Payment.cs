using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

/// <summary>The part of a payment that went to one instalment.</summary>
public sealed class PaymentAllocation
{
    private PaymentAllocation()
    {
    }

    internal PaymentAllocation(int instalmentNumber, decimal interest, decimal principal)
    {
        InstalmentNumber = instalmentNumber;
        Interest = interest;
        Principal = principal;
    }

    public int InstalmentNumber { get; private set; }

    public decimal Interest { get; private set; }

    public decimal Principal { get; private set; }
}

/// <summary>Money received for a loan and how it was used.</summary>
public sealed class Payment : Entity
{
    public const int ReferenceMaxLength = 50;
    public const int RecordedByMaxLength = 100;

    private readonly List<PaymentAllocation> _allocations = [];

    private Payment()
    {
    }

    internal Payment(PaymentDetails details, PaymentPlan plan, DateTimeOffset now)
    {
        PaymentDate = details.PaymentDate;
        Amount = details.Amount;
        Reference = Guard.OptionalText(details.Reference, "Reference", ReferenceMaxLength);
        RecordedBy = Guard.Text(details.RecordedBy, "Recorded by", RecordedByMaxLength);
        RecordedAt = now;
        InterestPaid = plan.InterestPaid;
        PrincipalPaid = plan.InstalmentPrincipalPaid;
        CapitalPrepaid = plan.CapitalPrepaid;
        IsSettlement = plan.IsSettlement;
        OverpaymentOption = plan.CapitalPrepaid > 0m ? details.OverpaymentOption : null;
        _allocations.AddRange(plan.Allocations.Select(a => new PaymentAllocation(a.InstalmentNumber, a.Interest, a.Principal)));
    }

    public int LoanId { get; private set; }

    public DateOnly PaymentDate { get; private set; }

    public decimal Amount { get; private set; }

    public string? Reference { get; private set; }

    /// <summary>Interest paid on instalments, including the accrued interest of an early settlement.</summary>
    public decimal InterestPaid { get; private set; }

    /// <summary>Capital paid on instalments.</summary>
    public decimal PrincipalPaid { get; private set; }

    /// <summary>Capital repaid ahead of the schedule by an overpayment.</summary>
    public decimal CapitalPrepaid { get; private set; }

    public bool IsSettlement { get; private set; }

    public OverpaymentOption? OverpaymentOption { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    public IReadOnlyList<PaymentAllocation> Allocations => _allocations;
}

public sealed record PaymentDetails(
    DateOnly PaymentDate,
    decimal Amount,
    string? Reference,
    OverpaymentOption OverpaymentOption,
    string RecordedBy);
