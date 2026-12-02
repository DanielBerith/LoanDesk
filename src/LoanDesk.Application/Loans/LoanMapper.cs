using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Loans;

namespace LoanDesk.Application.Loans;

internal static class LoanMapper
{
    public static LoanDto ToDto(Loan loan, Borrower borrower, DateOnly today) => new(
        loan.Id,
        loan.BorrowerId,
        borrower.BorrowerNumber,
        borrower.DisplayName,
        loan.Principal,
        loan.AnnualInterestRate,
        loan.TermMonths,
        loan.StartDate,
        loan.Purpose,
        loan.Status,
        loan.AllowedTransitions,
        loan.InstalmentAmount,
        loan.MaturityDate,
        loan.Status is LoanStatus.Active or LoanStatus.Settled ? Balance(loan, today) : null,
        loan.ArrearsSince,
        loan.CreatedBy,
        loan.CreatedAt,
        loan.ActivatedBy,
        loan.ActivatedAt,
        loan.SettledOn,
        loan.CancelledBy,
        loan.CancelledAt,
        loan.CancellationReason);

    public static LoanSummaryDto ToSummary(Loan loan, string borrowerNumber, string borrowerName) => new(
        loan.Id,
        loan.BorrowerId,
        borrowerNumber,
        borrowerName,
        loan.Principal,
        loan.AnnualInterestRate,
        loan.TermMonths,
        loan.StartDate,
        loan.Status,
        loan.InstalmentAmount,
        loan.MaturityDate,
        loan.CapitalOutstanding,
        loan.ArrearsSince);

    public static LoanBalanceDto Balance(Loan loan, DateOnly today)
    {
        var positions = loan.Positions;
        var arrears = ArrearsCalculator.Assess(positions, today);
        var next = positions.FirstOrDefault(p => !p.IsPaid && p.DueDate >= today);
        return new LoanBalanceDto(
            today,
            loan.TotalPaid,
            loan.InterestPaid,
            loan.CapitalPaid,
            loan.CapitalOutstanding,
            arrears.Amount,
            arrears.DaysInArrears,
            arrears.InstalmentsInArrears,
            positions.Count(p => p.IsPaid),
            positions.Count(p => !p.IsPaid),
            next?.DueDate,
            next?.Outstanding,
            loan.LastPaymentDate);
    }

    /// <summary>The stored schedule of an activated loan, with what has been paid.</summary>
    public static ScheduleDto Schedule(Loan loan, DateOnly today)
    {
        var instalments = loan.Instalments
            .OrderBy(i => i.Number)
            .Select(i =>
            {
                var p = i.Position;
                return new InstalmentDto(p.Number, p.DueDate, p.PrincipalDue, p.InterestDue, p.TotalDue, p.PrincipalPaid, p.InterestPaid, p.Outstanding, i.PaidOn, p.StateOn(today));
            })
            .ToList();
        var totalInterest = instalments.Sum(i => i.Interest);
        return new ScheduleDto(
            loan.Id,
            loan.Principal,
            loan.AnnualInterestRate,
            loan.TermMonths,
            loan.StartDate,
            loan.InstalmentAmount,
            totalInterest,
            loan.Principal + totalInterest,
            loan.MaturityDate,
            instalments);
    }

    /// <summary>The schedule the terms would give, before anything is stored or paid.</summary>
    public static ScheduleDto Preview(LoanTerms terms, int? loanId, DateOnly today)
    {
        var schedule = Amortisation.Schedule(terms);
        var summary = Amortisation.Summarise(schedule);
        var instalments = schedule
            .Select(s => new InstalmentDto(
                s.Number,
                s.DueDate,
                s.Principal,
                s.Interest,
                s.Total,
                0m,
                0m,
                s.Total,
                null,
                new InstalmentPosition(s.Number, s.DueDate, s.Principal, s.Interest, 0m, 0m).StateOn(today)))
            .ToList();
        return new ScheduleDto(
            loanId,
            terms.Principal,
            terms.AnnualInterestRate,
            terms.TermMonths,
            terms.StartDate,
            Amortisation.Instalment(terms.Principal, terms.MonthlyRate, terms.TermMonths),
            summary.TotalInterest,
            summary.TotalRepayable,
            summary.LastDueDate,
            instalments);
    }
}
