using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

public enum InstalmentState
{
    Upcoming,
    Due,
    Overdue,
    Paid,
}

/// <summary>What an instalment asks for and what has been paid towards it, without the database.</summary>
public sealed record InstalmentPosition(
    int Number,
    DateOnly DueDate,
    decimal PrincipalDue,
    decimal InterestDue,
    decimal PrincipalPaid,
    decimal InterestPaid)
{
    public decimal TotalDue => PrincipalDue + InterestDue;

    public decimal TotalPaid => PrincipalPaid + InterestPaid;

    public decimal InterestOutstanding => InterestDue - InterestPaid;

    public decimal PrincipalOutstanding => PrincipalDue - PrincipalPaid;

    public decimal Outstanding => TotalDue - TotalPaid;

    public bool IsPaid => Outstanding == 0m;

    /// <summary>Overdue means not fully paid after its due date; on the due date itself it is only due.</summary>
    public bool IsOverdueOn(DateOnly date) => !IsPaid && DueDate < date;

    public InstalmentState StateOn(DateOnly date) =>
        IsPaid ? InstalmentState.Paid
        : DueDate < date ? InstalmentState.Overdue
        : DueDate == date ? InstalmentState.Due
        : InstalmentState.Upcoming;
}

/// <summary>One scheduled monthly instalment of an active loan.</summary>
public sealed class Instalment : Entity
{
    private Instalment()
    {
    }

    internal Instalment(ScheduledInstalment scheduled)
    {
        Number = scheduled.Number;
        Reschedule(scheduled);
    }

    public int LoanId { get; private set; }

    public int Number { get; private set; }

    public DateOnly DueDate { get; private set; }

    public decimal PrincipalDue { get; private set; }

    public decimal InterestDue { get; private set; }

    public decimal PrincipalPaid { get; private set; }

    public decimal InterestPaid { get; private set; }

    /// <summary>The date of the payment that completed the instalment.</summary>
    public DateOnly? PaidOn { get; private set; }

    /// <summary>Set once the daily review has noticed that the instalment fell due.</summary>
    public bool DueNoticeRaised { get; private set; }

    public InstalmentPosition Position => new(Number, DueDate, PrincipalDue, InterestDue, PrincipalPaid, InterestPaid);

    internal void Apply(InstalmentAllocation allocation, DateOnly paymentDate)
    {
        if (allocation.InstalmentNumber != Number)
        {
            throw new InvalidOperationException($"Allocation for instalment {allocation.InstalmentNumber} applied to instalment {Number}.");
        }

        if (allocation.Interest > InterestDue - InterestPaid || allocation.Principal > PrincipalDue - PrincipalPaid)
        {
            throw new InvalidOperationException($"Allocation is more than instalment {Number} still asks for.");
        }

        InterestPaid += allocation.Interest;
        PrincipalPaid += allocation.Principal;
        if (Position.IsPaid)
        {
            PaidOn = paymentDate;
        }
    }

    /// <summary>Changes an instalment that nothing has been paid towards yet.</summary>
    internal void Reschedule(ScheduledInstalment scheduled)
    {
        if (PrincipalPaid != 0m || InterestPaid != 0m)
        {
            throw new InvalidOperationException($"Instalment {Number} has payments and cannot be rescheduled.");
        }

        DueDate = scheduled.DueDate;
        PrincipalDue = scheduled.Principal;
        InterestDue = scheduled.Interest;
    }

    internal void MarkDueNoticeRaised() => DueNoticeRaised = true;
}
