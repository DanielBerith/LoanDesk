using LoanDesk.Application.Common;
using LoanDesk.Domain.Borrowers;

namespace LoanDesk.Application.Borrowers;

public sealed record BorrowerDto(
    int Id,
    string BorrowerNumber,
    string DisplayName,
    string Email,
    bool IsActive,
    DateTimeOffset CreatedAt)
{
    public static BorrowerDto From(Borrower borrower) => new(
        borrower.Id,
        borrower.BorrowerNumber,
        borrower.DisplayName,
        borrower.Email,
        borrower.IsActive,
        borrower.CreatedAt);
}

public sealed record CreateBorrowerRequest(string? BorrowerNumber, string? DisplayName, string? Email);

public sealed record UpdateBorrowerRequest(string? DisplayName, string? Email);

public sealed record BorrowerQuery(
    string? Search = null,
    bool? IsActive = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
