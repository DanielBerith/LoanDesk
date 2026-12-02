using LoanDesk.Application.Abstractions;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.Application.Loans;
using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Application.Payments;

public sealed class PaymentService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public const string EntityName = "Payment";

    /// <summary>Records a payment against an active loan and allocates it to the schedule.</summary>
    public async Task<PaymentReceiptDto> RecordAsync(int loanId, RecordPaymentRequest request, CancellationToken cancellationToken)
    {
        PaymentValidator.Validate(request).ThrowIfInvalid();

        var loan = await LoanService.LoadAsync(db, loanId, tracking: true, cancellationToken);
        var reference = request.Reference?.Trim();
        if (!string.IsNullOrEmpty(reference)
            && await db.Payments.AnyAsync(p => p.LoanId == loanId && p.Reference == reference, cancellationToken))
        {
            throw new ConflictException($"A payment with reference {reference} has already been recorded for loan {loanId}.");
        }

        var today = timeProvider.Today();
        var details = new PaymentDetails(
            request.PaymentDate ?? today,
            request.Amount!.Value,
            reference,
            request.OverpaymentOption ?? OverpaymentOption.ReduceTerm,
            currentUser.Name);
        var payment = loan.RecordPayment(details, today, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        return new PaymentReceiptDto(
            PaymentDto.From(payment),
            loan.Status,
            loan.InstalmentAmount,
            loan.MaturityDate,
            loan.Instalments.Count(i => !i.Position.IsPaid),
            loan.CapitalOutstanding,
            loan.ArrearsOn(today).Amount);
    }

    public async Task<PagedResult<PaymentDto>> ListAsync(int loanId, PaymentQuery query, CancellationToken cancellationToken)
    {
        PaymentValidator.Validate(query).ThrowIfInvalid();
        await EnsureLoanExistsAsync(loanId, cancellationToken);

        var payments = db.Payments.AsNoTracking().Where(p => p.LoanId == loanId);
        if (query.From is { } from)
        {
            payments = payments.Where(p => p.PaymentDate >= from);
        }

        if (query.To is { } to)
        {
            payments = payments.Where(p => p.PaymentDate <= to);
        }

        return await payments
            .OrderByDescending(p => p.PaymentDate)
            .ThenByDescending(p => p.Id)
            .ToPagedResultAsync(query, PaymentDto.From, cancellationToken);
    }

    public async Task<PaymentDto> GetAsync(int loanId, int paymentId, CancellationToken cancellationToken)
    {
        await EnsureLoanExistsAsync(loanId, cancellationToken);
        var payment = await db.Payments.AsNoTracking()
            .Where(p => p.LoanId == loanId)
            .FindRequiredAsync(paymentId, EntityName, cancellationToken);
        return PaymentDto.From(payment);
    }

    /// <summary>What it would cost to repay the loan in full on a date from today up to 90 days ahead.</summary>
    public async Task<SettlementQuoteDto> QuoteSettlementAsync(int loanId, SettlementQuoteQuery query, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        PaymentValidator.Validate(query, today).ThrowIfInvalid();

        var loan = await LoanService.LoadAsync(db, loanId, tracking: false, cancellationToken);
        return SettlementQuoteDto.From(loan.Id, loan.QuoteSettlement(query.AsOf ?? today));
    }

    /// <summary>The loan's statement from its start date (or <c>from</c>) to today (or <c>to</c>).</summary>
    public async Task<LoanStatementDto> StatementAsync(int loanId, StatementQuery query, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        PaymentValidator.Validate(query, today).ThrowIfInvalid();

        var loan = await LoanService.LoadAsync(db, loanId, tracking: false, cancellationToken);
        if (loan.Status is not (LoanStatus.Active or LoanStatus.Settled))
        {
            throw new BusinessRuleException("loan_not_activated", $"Loan {loan.Id} is {loan.Status} and has no statement.");
        }

        var borrower = await db.Borrowers.AsNoTracking().FindRequiredAsync(loan.BorrowerId, BorrowerService.EntityName, cancellationToken);
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.LoanId == loanId)
            .Select(p => new StatementPayment(p.Id, p.PaymentDate, p.Amount, p.InterestPaid, p.PrincipalPaid, p.CapitalPrepaid, p.IsSettlement, p.Reference))
            .ToListAsync(cancellationToken);

        var from = query.From ?? loan.StartDate;
        var to = query.To ?? today;
        var statement = LoanStatementBuilder.Build(loan.Principal, loan.StartDate, loan.Positions, payments, from, to);
        return new LoanStatementDto(
            loan.Id,
            borrower.BorrowerNumber,
            borrower.DisplayName,
            loan.Principal,
            loan.AnnualInterestRate,
            loan.Status,
            statement.From,
            statement.To,
            statement.OpeningBalance,
            statement.ClosingBalance,
            statement.Totals,
            statement.Lines);
    }

    private async Task EnsureLoanExistsAsync(int loanId, CancellationToken cancellationToken)
    {
        if (!await db.Loans.AnyAsync(l => l.Id == loanId, cancellationToken))
        {
            throw new NotFoundException(LoanService.EntityName, loanId);
        }
    }
}
