using LoanDesk.Application.Abstractions;
using LoanDesk.Application.Common;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Application.Servicing;

public sealed record ServicingRunDto(
    int Id,
    DateOnly RunDate,
    ServicingTrigger Trigger,
    string RunBy,
    DateTimeOffset RanAt,
    int LoansReviewed,
    int InstalmentsFallenDue,
    int LoansEnteredArrears,
    int LoansInArrears,
    decimal AmountInArrears)
{
    public static ServicingRunDto From(ServicingRun run) => new(
        run.Id,
        run.RunDate,
        run.Trigger,
        run.RunBy,
        run.RanAt,
        run.LoansReviewed,
        run.InstalmentsFallenDue,
        run.LoansEnteredArrears,
        run.LoansInArrears,
        run.AmountInArrears);
}

public sealed record ServicingRunQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    ServicingTrigger? Trigger = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>
/// The daily review of every active loan: it notices instalments that have fallen due and loans that
/// have fallen into arrears, and raises the matching events once.
/// </summary>
public sealed class ServicingService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public const string EntityName = "Servicing run";

    public static ValidationResult Validate(ServicingRunQuery query) => new ValidationBuilder()
        .DateRange(query.From, query.To, "to", "from")
        .Defined(query.Trigger, "trigger")
        .Paging(query)
        .Build();

    /// <summary>Reviews all active loans as of today. Can be run any number of times; each event is raised once.</summary>
    public Task<ServicingRunDto> RunAsync(CancellationToken cancellationToken) =>
        RunAsync(ServicingTrigger.Manual, currentUser.Name, cancellationToken);

    /// <summary>Runs the review unless a scheduled review has already run today. Used by the daily job.</summary>
    public async Task<ServicingRunDto?> RunDueAsync(string runBy, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        var alreadyRun = await db.ServicingRuns.AnyAsync(r => r.RunDate == today && r.Trigger == ServicingTrigger.Scheduled, cancellationToken);
        return alreadyRun ? null : await RunAsync(ServicingTrigger.Scheduled, runBy, cancellationToken);
    }

    public async Task<PagedResult<ServicingRunDto>> ListAsync(ServicingRunQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var runs = db.ServicingRuns.AsNoTracking();
        if (query.From is { } from)
        {
            runs = runs.Where(r => r.RunDate >= from);
        }

        if (query.To is { } to)
        {
            runs = runs.Where(r => r.RunDate <= to);
        }

        if (query.Trigger is { } trigger)
        {
            runs = runs.Where(r => r.Trigger == trigger);
        }

        return await runs.OrderByDescending(r => r.Id).ToPagedResultAsync(query, ServicingRunDto.From, cancellationToken);
    }

    public async Task<ServicingRunDto> GetAsync(int id, CancellationToken cancellationToken) =>
        ServicingRunDto.From(await db.ServicingRuns.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    private async Task<ServicingRunDto> RunAsync(ServicingTrigger trigger, string runBy, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        var now = timeProvider.GetUtcNow();
        var loans = await db.Loans
            .Include(l => l.Instalments)
            .Where(l => l.Status == LoanStatus.Active)
            .OrderBy(l => l.Id)
            .ToListAsync(cancellationToken);

        var reviews = loans.Select(l => l.Review(today, now)).ToList();
        var run = new ServicingRun(today, trigger, runBy, ServicingSummary.From(reviews), now);
        db.ServicingRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return ServicingRunDto.From(run);
    }
}
