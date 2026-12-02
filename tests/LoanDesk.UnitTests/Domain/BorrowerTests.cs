using LoanDesk.Domain.Borrowers;
using LoanDesk.Domain.Common;

namespace LoanDesk.UnitTests.Domain;

public class BorrowerTests
{
    [Fact]
    public void New_borrower_is_active_with_tidied_details()
    {
        var borrower = new Borrower(" b-101 ", " Borrower 101 ", " Borrower101@Example.COM ", TestData.Now);

        Assert.Equal(("B-101", "Borrower 101", "borrower101@example.com", true), (borrower.BorrowerNumber, borrower.DisplayName, borrower.Email, borrower.IsActive));
        Assert.Equal(TestData.Now, borrower.CreatedAt);
    }

    [Fact]
    public void Details_are_required()
    {
        Assert.Equal("required", Assert.Throws<BusinessRuleException>(() => new Borrower("B1", " ", "a@example.com", TestData.Now)).Code);
        Assert.Equal("too_long", Assert.Throws<BusinessRuleException>(() => new Borrower(new string('B', 21), "Name", "a@example.com", TestData.Now)).Code);
    }

    [Fact]
    public void Update_changes_name_and_email()
    {
        var borrower = TestData.Borrower();

        borrower.UpdateDetails("Borrower Renamed", "Renamed@Example.com");

        Assert.Equal(("Borrower Renamed", "renamed@example.com"), (borrower.DisplayName, borrower.Email));
    }

    [Fact]
    public void Borrower_with_open_loans_stays_active()
    {
        var borrower = TestData.Borrower();

        var exception = Assert.Throws<BusinessRuleException>(() => borrower.Deactivate(openLoans: 2));

        Assert.Equal(("borrower_has_open_loans", "Borrower B001 has 2 open loans and cannot be deactivated."), (exception.Code, exception.Message));
        Assert.True(borrower.IsActive);
    }

    [Fact]
    public void Message_for_one_open_loan_is_singular()
    {
        Assert.Contains("has 1 open loan and", Assert.Throws<BusinessRuleException>(() => TestData.Borrower().Deactivate(1)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deactivate_and_activate_change_the_flag_once()
    {
        var borrower = TestData.Borrower();

        borrower.Deactivate(0);
        var again = Assert.Throws<BusinessRuleException>(() => borrower.Deactivate(0));
        borrower.Activate();

        Assert.Equal("borrower_already_inactive", again.Code);
        Assert.True(borrower.IsActive);
        Assert.Equal("borrower_already_active", Assert.Throws<BusinessRuleException>(borrower.Activate).Code);
    }

    [Fact]
    public void Inactive_borrower_cannot_borrow()
    {
        var exception = Assert.Throws<BusinessRuleException>(TestData.Borrower(active: false).EnsureCanBorrow);

        Assert.Equal("borrower_inactive", exception.Code);
    }

    [Fact]
    public void Active_borrower_can_borrow()
    {
        TestData.Borrower().EnsureCanBorrow();
    }
}
