using LoanDesk.Application.Abstractions;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Loans;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Application.Loans;

public sealed class LoanService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public const string EntityName = Loan.EntityName;

    public async Task<PagedResult<LoanSummaryDto>> ListAsync(LoanQuery query, CancellationToken cancellationToken)
    {
        LoanValidator.Validate(query).ThrowIfInvalid();

        var loans = db.Loans.AsNoTracking();
        if (query.BorrowerId is { } borrowerId)
        {
            loans = loans.Where(l => l.BorrowerId == borrowerId);
        }

        if (query.Status is { } status)
        {
            loans = loans.Where(l => l.Status == status);
        }

        if (query.InArrears is { } inArrears)
        {
            loans = inArrears ? loans.Where(l => l.ArrearsSince != null) : loans.Where(l => l.ArrearsSince == null);
        }

        if (query.StartedFrom is { } from)
        {
            loans = loans.Where(l => l.StartDate >= from);
        }

        if (query.StartedTo is { } to)
        {
            loans = loans.Where(l => l.StartDate <= to);
        }

        if (query.MinPrincipal is { } minPrincipal)
        {
            loans = loans.Where(l => l.Principal >= minPrincipal);
        }

        if (query.MaxPrincipal is { } maxPrincipal)
        {
            loans = loans.Where(l => l.Principal <= maxPrincipal);
        }

        var rows =
            from l in loans
            join b in db.Borrowers on l.BorrowerId equals b.Id
            orderby l.StartDate descending, l.Id descending
            select new { Loan = l, b.BorrowerNumber, b.DisplayName };
        return await rows.ToPagedResultAsync(
            query,
            row => LoanMapper.ToSummary(row.Loan, row.BorrowerNumber, row.DisplayName),
            cancellationToken);
    }

    public async Task<LoanDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var loan = await LoadAsync(id, tracking: false, cancellationToken);
        return await ToDtoAsync(loan, cancellationToken);
    }

    public async Task<LoanDto> CreateAsync(CreateLoanRequest request, CancellationToken cancellationToken)
    {
        LoanValidator.Validate(request, timeProvider.Today()).ThrowIfInvalid();

        var borrower = await db.Borrowers.FindRequiredAsync(request.BorrowerId!.Value, BorrowerService.EntityName, cancellationToken);
        borrower.EnsureCanBorrow();
        var terms = LoanTerms.Create(request.Principal!.Value, request.AnnualInterestRate!.Value, request.TermMonths!.Value, request.StartDate!.Value);
        var loan = new Loan(borrower.Id, terms, request.Purpose, currentUser.Name, timeProvider.GetUtcNow());
        db.Loans.Add(loan);
        await db.SaveChangesAsync(cancellationToken);
        return LoanMapper.ToDto(loan, borrower, timeProvider.Today());
    }

    public async Task<LoanDto> UpdateAsync(int id, UpdateLoanRequest request, CancellationToken cancellationToken)
    {
        LoanValidator.Validate(request, timeProvider.Today()).ThrowIfInvalid();

        var loan = await LoadAsync(id, tracking: true, cancellationToken);
        var terms = LoanTerms.Create(request.Principal!.Value, request.AnnualInterestRate!.Value, request.TermMonths!.Value, request.StartDate!.Value);
        loan.ChangeTerms(terms, request.Purpose);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(loan, cancellationToken);
    }

    /// <summary>
    /// Pays out a draft loan and stores its repayment schedule. The borrower is known to be active:
    /// a borrower with a draft loan cannot be deactivated.
    /// </summary>
    public async Task<LoanDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var loan = await LoadAsync(id, tracking: true, cancellationToken);
        loan.Activate(currentUser.Name, timeProvider.Today(), timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(loan, cancellationToken);
    }

    public async Task<LoanDto> CancelAsync(int id, CancelLoanRequest request, CancellationToken cancellationToken)
    {
        LoanValidator.Validate(request).ThrowIfInvalid();

        var loan = await LoadAsync(id, tracking: true, cancellationToken);
        loan.Cancel(currentUser.Name, request.Reason!, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(loan, cancellationToken);
    }

    /// <summary>The stored schedule of an activated loan, or the schedule a draft would get.</summary>
    public async Task<ScheduleDto> ScheduleAsync(int id, CancellationToken cancellationToken)
    {
        var loan = await LoadAsync(id, tracking: false, cancellationToken);
        var today = timeProvider.Today();
        return loan.Instalments.Count > 0
            ? LoanMapper.Schedule(loan, today)
            : LoanMapper.Preview(loan.Terms, loan.Id, today);
    }

    public ScheduleDto Preview(SchedulePreviewQuery query)
    {
        var today = timeProvider.Today();
        LoanValidator.Validate(query, today).ThrowIfInvalid();
        var terms = LoanTerms.Create(query.Principal!.Value, query.AnnualInterestRate!.Value, query.TermMonths!.Value, query.StartDate!.Value);
        return LoanMapper.Preview(terms, null, today);
    }

    internal static async Task<Loan> LoadAsync(IAppDbContext db, int id, bool tracking, CancellationToken cancellationToken)
    {
        var loans = db.Loans.Include(l => l.Instalments).AsQueryable();
        if (!tracking)
        {
            loans = loans.AsNoTracking();
        }

        return await loans.FindRequiredAsync(id, EntityName, cancellationToken);
    }

    private Task<Loan> LoadAsync(int id, bool tracking, CancellationToken cancellationToken) =>
        LoadAsync(db, id, tracking, cancellationToken);

    private async Task<LoanDto> ToDtoAsync(Loan loan, CancellationToken cancellationToken)
    {
        var borrower = await db.Borrowers.AsNoTracking().FindRequiredAsync(loan.BorrowerId, BorrowerService.EntityName, cancellationToken);
        return LoanMapper.ToDto(loan, borrower, timeProvider.Today());
    }
}
