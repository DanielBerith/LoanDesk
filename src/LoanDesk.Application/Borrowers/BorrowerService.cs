using LoanDesk.Application.Abstractions;
using LoanDesk.Application.Common;
using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Loans;
using Microsoft.EntityFrameworkCore;

namespace LoanDesk.Application.Borrowers;

public sealed class BorrowerService(IAppDbContext db, TimeProvider timeProvider)
{
    public const string EntityName = "Borrower";

    public async Task<PagedResult<BorrowerDto>> ListAsync(BorrowerQuery query, CancellationToken cancellationToken)
    {
        BorrowerValidator.Validate(query).ThrowIfInvalid();

        var borrowers = db.Borrowers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            borrowers = borrowers.Where(b =>
                EF.Functions.Like(b.DisplayName, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(b.BorrowerNumber, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(b.Email, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.IsActive is { } isActive)
        {
            borrowers = borrowers.Where(b => b.IsActive == isActive);
        }

        return await borrowers
            .OrderBy(b => b.BorrowerNumber)
            .ToPagedResultAsync(query, BorrowerDto.From, cancellationToken);
    }

    public async Task<BorrowerDto> GetAsync(int id, CancellationToken cancellationToken) =>
        BorrowerDto.From(await db.Borrowers.AsNoTracking().FindRequiredAsync(id, EntityName, cancellationToken));

    public async Task<BorrowerDto> CreateAsync(CreateBorrowerRequest request, CancellationToken cancellationToken)
    {
        BorrowerValidator.Validate(request).ThrowIfInvalid();

        var borrower = new Borrower(request.BorrowerNumber!, request.DisplayName!, request.Email!, timeProvider.GetUtcNow());
        if (await db.Borrowers.AnyAsync(b => b.BorrowerNumber == borrower.BorrowerNumber, cancellationToken))
        {
            throw new ConflictException($"Borrower number {borrower.BorrowerNumber} is already in use.");
        }

        await EnsureEmailIsFreeAsync(borrower.Email, null, cancellationToken);
        db.Borrowers.Add(borrower);
        await db.SaveChangesAsync(cancellationToken);
        return BorrowerDto.From(borrower);
    }

    public async Task<BorrowerDto> UpdateAsync(int id, UpdateBorrowerRequest request, CancellationToken cancellationToken)
    {
        BorrowerValidator.Validate(request).ThrowIfInvalid();

        var borrower = await db.Borrowers.FindRequiredAsync(id, EntityName, cancellationToken);
        borrower.UpdateDetails(request.DisplayName!, request.Email!);
        await EnsureEmailIsFreeAsync(borrower.Email, borrower.Id, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return BorrowerDto.From(borrower);
    }

    /// <summary>Deactivates a borrower who has no draft or active loans.</summary>
    public async Task<BorrowerDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var borrower = await db.Borrowers.FindRequiredAsync(id, EntityName, cancellationToken);
        var openLoans = await db.Loans.CountAsync(
            l => l.BorrowerId == id && (l.Status == LoanStatus.Draft || l.Status == LoanStatus.Active),
            cancellationToken);
        borrower.Deactivate(openLoans);
        await db.SaveChangesAsync(cancellationToken);
        return BorrowerDto.From(borrower);
    }

    public async Task<BorrowerDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var borrower = await db.Borrowers.FindRequiredAsync(id, EntityName, cancellationToken);
        borrower.Activate();
        await db.SaveChangesAsync(cancellationToken);
        return BorrowerDto.From(borrower);
    }

    private async Task EnsureEmailIsFreeAsync(string email, int? exceptBorrowerId, CancellationToken cancellationToken)
    {
        var taken = await db.Borrowers.AnyAsync(
            b => b.Email == email && (exceptBorrowerId == null || b.Id != exceptBorrowerId),
            cancellationToken);
        if (taken)
        {
            throw new ConflictException($"Email {email} is already used by another borrower.");
        }
    }
}
