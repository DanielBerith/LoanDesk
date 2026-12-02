using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Loans;

public enum LoanStatus
{
    Draft,
    Active,
    Settled,
    Cancelled,
}

/// <summary>What one daily review found for a loan.</summary>
public sealed record LoanReview(int InstalmentsFallenDue, bool EnteredArrears, ArrearsStatus Arrears);

/// <summary>
/// A loan from draft to settlement. Activation builds the repayment schedule; payments are allocated
/// to it; overpayments reduce the capital and recalculate the instalments not yet due.
/// </summary>
public sealed class Loan : AggregateRoot
{
    public const string EntityName = "Loan";
    public const int PurposeMaxLength = 200;
    public const int ActorMaxLength = 100;
    public const int ReasonMaxLength = 500;

    /// <summary>A loan can be activated at most this many days before its start date.</summary>
    public const int MaxDaysActivatedBeforeStart = 30;

    public static readonly StatusTransitions<LoanStatus> Transitions = new StatusTransitions<LoanStatus>(EntityName)
        .Allow(LoanStatus.Draft, LoanStatus.Active, LoanStatus.Cancelled)
        .Allow(LoanStatus.Active, LoanStatus.Settled);

    private readonly List<Instalment> _instalments = [];
    private readonly List<Payment> _payments = [];

    private Loan()
    {
    }

    public Loan(int borrowerId, LoanTerms terms, string? purpose, string createdBy, DateTimeOffset now)
    {
        BorrowerId = borrowerId;
        SetTerms(terms, purpose);
        Status = LoanStatus.Draft;
        CreatedBy = Guard.Text(createdBy, "Created by", ActorMaxLength);
        CreatedAt = now;
    }

    public int BorrowerId { get; private set; }

    public decimal Principal { get; private set; }

    public decimal AnnualInterestRate { get; private set; }

    public int TermMonths { get; private set; }

    public DateOnly StartDate { get; private set; }

    public string? Purpose { get; private set; }

    public LoanStatus Status { get; private set; }

    /// <summary>The regular monthly instalment; zero until the loan is activated.</summary>
    public decimal InstalmentAmount { get; private set; }

    /// <summary>The due date of the last instalment as currently scheduled.</summary>
    public DateOnly? MaturityDate { get; private set; }

    public decimal TotalPaid { get; private set; }

    public decimal InterestPaid { get; private set; }

    /// <summary>Capital repaid, through instalments and overpayments.</summary>
    public decimal CapitalPaid { get; private set; }

    public DateOnly? LastPaymentDate { get; private set; }

    /// <summary>Set by the daily review when the loan falls into arrears; cleared when the arrears are paid.</summary>
    public DateOnly? ArrearsSince { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public string? ActivatedBy { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateOnly? SettledOn { get; private set; }

    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public IReadOnlyList<Instalment> Instalments => _instalments;

    public IReadOnlyList<Payment> Payments => _payments;

    public LoanTerms Terms => LoanTerms.Restore(Principal, AnnualInterestRate, TermMonths, StartDate);

    public decimal CapitalOutstanding => Status == LoanStatus.Active ? Principal - CapitalPaid : 0m;

    public IReadOnlyList<LoanStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    public IReadOnlyList<InstalmentPosition> Positions => _instalments.OrderBy(i => i.Number).Select(i => i.Position).ToList();

    public void ChangeTerms(LoanTerms terms, string? purpose)
    {
        if (Status != LoanStatus.Draft)
        {
            throw new BusinessRuleException("loan_not_draft", $"Loan {Id} is {Status}; only draft loans can be changed.");
        }

        SetTerms(terms, purpose);
    }

    /// <summary>Pays out the loan and fixes its repayment schedule.</summary>
    public void Activate(string activatedBy, DateOnly today, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, LoanStatus.Active);
        var earliest = StartDate.AddDays(-MaxDaysActivatedBeforeStart);
        if (today < earliest)
        {
            throw new BusinessRuleException(
                "start_date_too_far",
                $"Loan {Id} starts on {StartDate:yyyy-MM-dd} and can be activated from {earliest:yyyy-MM-dd}.");
        }

        var terms = Terms;
        var schedule = Amortisation.Schedule(terms);
        _instalments.AddRange(schedule.Select(s => new Instalment(s)));
        InstalmentAmount = Amortisation.Instalment(terms.Principal, terms.MonthlyRate, terms.TermMonths);
        MaturityDate = schedule[^1].DueDate;
        Status = LoanStatus.Active;
        ActivatedBy = Guard.Text(activatedBy, "Activated by", ActorMaxLength);
        ActivatedAt = now;
    }

    public void Cancel(string cancelledBy, string reason, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, LoanStatus.Cancelled);
        CancellationReason = Guard.Text(reason, "Cancellation reason", ReasonMaxLength);
        CancelledBy = Guard.Text(cancelledBy, "Cancelled by", ActorMaxLength);
        CancelledAt = now;
        Status = LoanStatus.Cancelled;
    }

    public SettlementQuote QuoteSettlement(DateOnly asOf)
    {
        EnsureActive();
        return SettlementCalculator.Quote(Positions, StartDate, asOf);
    }

    public ArrearsStatus ArrearsOn(DateOnly asOf) => ArrearsCalculator.Assess(Positions, asOf);

    /// <summary>Records a payment received on or before today and applies it to the schedule.</summary>
    public Payment RecordPayment(PaymentDetails details, DateOnly today, DateTimeOffset now)
    {
        EnsureActive();
        Guard.PositiveAmount(details.Amount, "Payment amount");
        var date = details.PaymentDate;
        if (date < StartDate)
        {
            throw new BusinessRuleException("payment_before_start", $"The payment date {date:yyyy-MM-dd} is before the loan started on {StartDate:yyyy-MM-dd}.");
        }

        if (date > today)
        {
            throw new BusinessRuleException("payment_in_future", $"The payment date {date:yyyy-MM-dd} is in the future.");
        }

        if (LastPaymentDate is { } last && date < last)
        {
            throw new BusinessRuleException(
                "payment_out_of_order",
                $"Payments are recorded in date order; the last payment was on {last:yyyy-MM-dd}.");
        }

        var plan = PaymentAllocator.Plan(Positions, StartDate, details.Amount, date);
        if (plan.Settlement is { CurrentInstalmentNumber: { } current } quote)
        {
            InstalmentNumbered(current).Reschedule(
                new ScheduledInstalment(current, date, quote.CapitalNotYetDue, quote.CapitalNotYetDue, quote.AccruedInterest));
            _instalments.RemoveAll(i => i.Number > current);
            MaturityDate = date;
        }

        foreach (var allocation in plan.Allocations)
        {
            InstalmentNumbered(allocation.InstalmentNumber).Apply(allocation, date);
        }

        if (plan.CapitalPrepaid > 0m)
        {
            Recalculate(plan.CapitalPrepaid, date, details.OverpaymentOption);
        }

        var payment = new Payment(details, plan, now);
        _payments.Add(payment);
        TotalPaid += plan.Total;
        InterestPaid += plan.InterestPaid;
        CapitalPaid += plan.CapitalPaid;
        LastPaymentDate = date;

        if (_instalments.All(i => i.Position.IsPaid))
        {
            Settle(date, now);
        }
        else if (ArrearsSince is not null && !ArrearsOn(today).IsInArrears)
        {
            ArrearsSince = null;
        }

        return payment;
    }

    /// <summary>
    /// The daily review: notices instalments that have fallen due and whether the loan has fallen into
    /// arrears, raising each event once.
    /// </summary>
    public LoanReview Review(DateOnly asOf, DateTimeOffset now)
    {
        if (Status != LoanStatus.Active)
        {
            return new LoanReview(0, false, ArrearsCalculator.Assess([], asOf));
        }

        var fallenDue = 0;
        foreach (var instalment in _instalments.Where(i => i.DueDate <= asOf && !i.DueNoticeRaised).OrderBy(i => i.Number))
        {
            instalment.MarkDueNoticeRaised();
            var position = instalment.Position;
            if (position.IsPaid)
            {
                continue;
            }

            fallenDue++;
            var (loanId, borrowerId) = (Id, BorrowerId);
            Raise(() => new InstalmentDue(loanId, borrowerId, position.Number, position.DueDate, position.Outstanding, now));
        }

        var arrears = ArrearsOn(asOf);
        var entered = false;
        if (arrears.IsInArrears && ArrearsSince is null)
        {
            ArrearsSince = arrears.OldestDueDate;
            entered = true;
            var (loanId, borrowerId) = (Id, BorrowerId);
            Raise(() => new LoanInArrears(loanId, borrowerId, arrears.Amount, arrears.OldestDueDate!.Value, arrears.DaysInArrears, now));
        }
        else if (!arrears.IsInArrears)
        {
            ArrearsSince = null;
        }

        return new LoanReview(fallenDue, entered, arrears);
    }

    private void Recalculate(decimal capitalPrepaid, DateOnly paymentDate, OverpaymentOption option)
    {
        var future = _instalments.Where(i => i.DueDate > paymentDate).OrderBy(i => i.Number).ToList();
        var capital = future.Sum(i => i.PrincipalDue) - capitalPrepaid;
        var slots = future.Select(i => new DueDateSlot(i.Number, i.DueDate)).ToList();
        var monthlyRate = LoanTerms.MonthlyRateFor(AnnualInterestRate);
        var schedule = option == OverpaymentOption.ReduceInstalment
            ? Amortisation.EqualInstalments(capital, monthlyRate, slots)
            : Amortisation.WithInstalment(capital, monthlyRate, InstalmentAmount, slots);

        for (var i = 0; i < future.Count; i++)
        {
            if (i < schedule.Count)
            {
                future[i].Reschedule(schedule[i]);
            }
            else
            {
                _instalments.Remove(future[i]);
            }
        }

        if (option == OverpaymentOption.ReduceInstalment)
        {
            InstalmentAmount = Amortisation.Instalment(capital, monthlyRate, slots.Count);
        }

        MaturityDate = _instalments.Max(i => i.DueDate);
    }

    private void Settle(DateOnly settledOn, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, LoanStatus.Settled);
        Status = LoanStatus.Settled;
        SettledOn = settledOn;
        ArrearsSince = null;
        var early = settledOn < Terms.MaturityDate;
        var (loanId, borrowerId, totalPaid, interestPaid) = (Id, BorrowerId, TotalPaid, InterestPaid);
        Raise(() => new LoanSettled(loanId, borrowerId, settledOn, early, totalPaid, interestPaid, now));
    }

    private Instalment InstalmentNumbered(int number) =>
        _instalments.SingleOrDefault(i => i.Number == number)
            ?? throw new InvalidOperationException($"Loan {Id} has no instalment {number}.");

    private void EnsureActive()
    {
        if (Status != LoanStatus.Active)
        {
            throw new BusinessRuleException("loan_not_active", $"Loan {Id} is {Status}, not active.");
        }
    }

    private void SetTerms(LoanTerms terms, string? purpose)
    {
        Principal = terms.Principal;
        AnnualInterestRate = terms.AnnualInterestRate;
        TermMonths = terms.TermMonths;
        StartDate = terms.StartDate;
        Purpose = Guard.OptionalText(purpose, "Purpose", PurposeMaxLength);
    }
}
