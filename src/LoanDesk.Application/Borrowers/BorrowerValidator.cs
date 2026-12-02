using System.Text.RegularExpressions;
using LoanDesk.Application.Common;
using LoanDesk.Domain.Borrowers;

namespace LoanDesk.Application.Borrowers;

public static partial class BorrowerValidator
{
    public const int SearchMaxLength = 100;

    public static ValidationResult Validate(CreateBorrowerRequest request) => new ValidationBuilder()
        .Required(request.BorrowerNumber, "borrowerNumber", Borrower.BorrowerNumberMaxLength)
        .Matches(request.BorrowerNumber, "borrowerNumber", BorrowerNumberPattern(), "Can only contain letters, digits and dashes.")
        .Required(request.DisplayName, "displayName", Borrower.DisplayNameMaxLength)
        .Email(request.Email, "email", Borrower.EmailMaxLength)
        .Build();

    public static ValidationResult Validate(UpdateBorrowerRequest request) => new ValidationBuilder()
        .Required(request.DisplayName, "displayName", Borrower.DisplayNameMaxLength)
        .Email(request.Email, "email", Borrower.EmailMaxLength)
        .Build();

    public static ValidationResult Validate(BorrowerQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", SearchMaxLength)
        .Paging(query)
        .Build();

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex BorrowerNumberPattern();
}
