using LoanDesk.Application.Abstractions;
using LoanDesk.Application.Common;
using LoanDesk.Domain.Loans;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Application.Arrears;

public sealed record ArrearsQuery(
    DateOnly? AsOf = null,
    int? MinDaysInArrears = null,
    ArrearsBucket? Bucket = null,
    int? BorrowerId = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record ArrearsLoanDto(
    int LoanId,
    int BorrowerId,
    string BorrowerNumber,
    string BorrowerName,
    decimal InstalmentAmount,
    decimal CapitalOutstanding,
    decimal ArrearsAmount,
    decimal InterestInArrears,
    decimal CapitalInArrears,
    int InstalmentsInArrears,
    DateOnly OldestDueDate,
    int DaysInArrears,
    ArrearsBucket Bucket,
    DateOnly? LastPaymentDate);

public sealed record ArrearsBucketDto(ArrearsBucket Bucket, int Loans, decimal Amount);

public sealed record ArrearsReportDto(
    DateOnly AsOf,
    int LoansInArrears,
    decimal TotalInArrears,
    IReadOnlyList<ArrearsBucketDto> Buckets,
    PagedResult<ArrearsLoanDto> Loans);

/// <summary>
/// Lists active loans with instalments unpaid after their due date, most days behind first. A date
/// ahead of today shows what will be in arrears then if nothing more is paid.
/// </summary>
public sealed class ArrearsService(IAppDbContext db, TimeProvider timeProvider)
{
    public const int MaxDaysAhead = 366;

    public static ValidationResult Validate(ArrearsQuery query, DateOnly today)
    {
        var latest = today.AddDays(MaxDaysAhead);
        return new ValidationBuilder()
            .Must(query.AsOf is null || (query.AsOf >= today && query.AsOf <= latest), "asOf", $"Must be between {today:yyyy-MM-dd} and {latest:yyyy-MM-dd}.")
            .Range(query.MinDaysInArrears, "minDaysInArrears", 1, 100_000)
            .Defined(query.Bucket, "bucket")
            .Id(query.BorrowerId, "borrowerId", required: false)
            .Paging(query)
            .Build();
    }

    public async Task<ArrearsReportDto> ReportAsync(ArrearsQuery query, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        Validate(query, today).ThrowIfInvalid();
        var asOf = query.AsOf ?? today;

        var loans = db.Loans.AsNoTracking().Include(l => l.Instalments).Where(l => l.Status == LoanStatus.Active);
        if (query.BorrowerId is { } borrowerId)
        {
            loans = loans.Where(l => l.BorrowerId == borrowerId);
        }

        var rows = await (
            from l in loans
            join b in db.Borrowers on l.BorrowerId equals b.Id
            select new { Loan = l, b.BorrowerNumber, b.DisplayName }).ToListAsync(cancellationToken);

        var (minDays, maxDays) = query.Bucket is { } bucket ? ArrearsCalculator.DaysIn(bucket) : (1, int.MaxValue);
        minDays = Math.Max(minDays, query.MinDaysInArrears ?? 1);

        var inArrears = rows
            .Select(r => (Row: r, Status: r.Loan.ArrearsOn(asOf)))
            .Where(x => x.Status.IsInArrears && x.Status.DaysInArrears >= minDays && x.Status.DaysInArrears <= maxDays)
            .Select(x => new ArrearsLoanDto(
                x.Row.Loan.Id,
                x.Row.Loan.BorrowerId,
                x.Row.BorrowerNumber,
                x.Row.DisplayName,
                x.Row.Loan.InstalmentAmount,
                x.Row.Loan.CapitalOutstanding,
                x.Status.Amount,
                x.Status.InterestInArrears,
                x.Status.CapitalInArrears,
                x.Status.InstalmentsInArrears,
                x.Status.OldestDueDate!.Value,
                x.Status.DaysInArrears,
                x.Status.Bucket!.Value,
                x.Row.Loan.LastPaymentDate))
            .OrderByDescending(a => a.DaysInArrears)
            .ThenByDescending(a => a.ArrearsAmount)
            .ThenBy(a => a.LoanId)
            .ToList();

        var buckets = Enum.GetValues<ArrearsBucket>()
            .Select(b => new ArrearsBucketDto(
                b,
                inArrears.Count(a => a.Bucket == b),
                inArrears.Where(a => a.Bucket == b).Sum(a => a.ArrearsAmount)))
            .ToList();
        return new ArrearsReportDto(asOf, inArrears.Count, inArrears.Sum(a => a.ArrearsAmount), buckets, inArrears.ToPagedResult(query));
    }
}
