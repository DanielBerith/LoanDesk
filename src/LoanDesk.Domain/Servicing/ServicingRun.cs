using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.Domain.Servicing;

public enum ServicingTrigger
{
    Manual,
    Scheduled,
}

/// <summary>Totals of one daily review over all active loans.</summary>
public sealed record ServicingSummary(
    int LoansReviewed,
    int InstalmentsFallenDue,
    int LoansEnteredArrears,
    int LoansInArrears,
    decimal AmountInArrears)
{
    public static ServicingSummary From(IReadOnlyCollection<LoanReview> reviews) => new(
        reviews.Count,
        reviews.Sum(r => r.InstalmentsFallenDue),
        reviews.Count(r => r.EnteredArrears),
        reviews.Count(r => r.Arrears.IsInArrears),
        reviews.Sum(r => r.Arrears.Amount));
}

/// <summary>A record of one daily review: which day it covered, who started it and what it found.</summary>
public sealed class ServicingRun : AggregateRoot
{
    public const int RunByMaxLength = 100;

    private ServicingRun()
    {
    }

    public ServicingRun(DateOnly runDate, ServicingTrigger trigger, string runBy, ServicingSummary summary, DateTimeOffset now)
    {
        RunDate = runDate;
        Trigger = trigger;
        RunBy = Guard.Text(runBy, "Run by", RunByMaxLength);
        RanAt = now;
        LoansReviewed = summary.LoansReviewed;
        InstalmentsFallenDue = summary.InstalmentsFallenDue;
        LoansEnteredArrears = summary.LoansEnteredArrears;
        LoansInArrears = summary.LoansInArrears;
        AmountInArrears = summary.AmountInArrears;
    }

    public DateOnly RunDate { get; private set; }

    public ServicingTrigger Trigger { get; private set; }

    public string RunBy { get; private set; } = string.Empty;

    public DateTimeOffset RanAt { get; private set; }

    public int LoansReviewed { get; private set; }

    public int InstalmentsFallenDue { get; private set; }

    public int LoansEnteredArrears { get; private set; }

    public int LoansInArrears { get; private set; }

    public decimal AmountInArrears { get; private set; }
}
