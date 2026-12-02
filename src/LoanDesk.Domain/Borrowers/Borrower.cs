using LoanDesk.Domain.Common;

namespace LoanDesk.Domain.Borrowers;

public sealed class Borrower : AggregateRoot
{
    public const int BorrowerNumberMaxLength = 20;
    public const int DisplayNameMaxLength = 100;
    public const int EmailMaxLength = 254;

    private Borrower()
    {
    }

    public Borrower(string borrowerNumber, string displayName, string email, DateTimeOffset now)
    {
        BorrowerNumber = Guard.Text(borrowerNumber, "Borrower number", BorrowerNumberMaxLength).ToUpperInvariant();
        SetDetails(displayName, email);
        IsActive = true;
        CreatedAt = now;
    }

    public string BorrowerNumber { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void UpdateDetails(string displayName, string email) => SetDetails(displayName, email);

    /// <summary>Only active borrowers can take out new loans.</summary>
    public void EnsureCanBorrow()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("borrower_inactive", $"Borrower {BorrowerNumber} is inactive and cannot take out a loan.");
        }
    }

    /// <summary>Deactivates the borrower. The caller states how many loans are still open.</summary>
    public void Deactivate(int openLoans)
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("borrower_already_inactive", $"Borrower {BorrowerNumber} is already inactive.");
        }

        if (openLoans > 0)
        {
            throw new BusinessRuleException(
                "borrower_has_open_loans",
                $"Borrower {BorrowerNumber} has {openLoans} open loan{(openLoans == 1 ? string.Empty : "s")} and cannot be deactivated.");
        }

        IsActive = false;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("borrower_already_active", $"Borrower {BorrowerNumber} is already active.");
        }

        IsActive = true;
    }

    private void SetDetails(string displayName, string email)
    {
        DisplayName = Guard.Text(displayName, "Display name", DisplayNameMaxLength);
        Email = Guard.Text(email, "Email", EmailMaxLength).ToLowerInvariant();
    }
}
