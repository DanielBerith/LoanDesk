using LoanDesk.Domain.Common;
using LoanDesk.Domain.Loans;

namespace LoanDesk.UnitTests.Domain;

public class LoanTermsTests
{
    [Fact]
    public void Valid_terms_keep_their_values()
    {
        var terms = LoanTerms.Create(12_000m, 12.5m, 24, new DateOnly(2026, 1, 10));

        Assert.Equal((12_000m, 12.5m, 24, new DateOnly(2026, 1, 10)), (terms.Principal, terms.AnnualInterestRate, terms.TermMonths, terms.StartDate));
    }

    [Theory]
    [InlineData(0, 12, 12)]
    [InlineData(-100, 12, 12)]
    [InlineData(10000000.01, 12, 12)]
    [InlineData(1000.005, 12, 12)]
    [InlineData(1000, -0.1, 12)]
    [InlineData(1000, 100.01, 12)]
    [InlineData(1000, 1.00001, 12)]
    [InlineData(1000, 12, 0)]
    [InlineData(100000, 12, 481)]
    [InlineData(100, 12, 120)]
    public void Invalid_terms_are_refused(decimal principal, decimal rate, int term)
    {
        var exception = Assert.Throws<BusinessRuleException>(() => LoanTerms.Create(principal, rate, term, TestData.Start));

        Assert.Equal("invalid_loan_terms", exception.Code);
    }

    [Theory]
    [InlineData(10000000, 0, 1)]
    [InlineData(480, 100, 480)]
    [InlineData(1, 99.9999, 1)]
    public void Boundary_terms_are_accepted(decimal principal, decimal rate, int term)
    {
        Assert.Equal(principal, LoanTerms.Create(principal, rate, term, TestData.Start).Principal);
    }

    [Fact]
    public void Principal_below_one_per_month_names_the_rule()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => LoanTerms.Create(100m, 5m, 101, TestData.Start));

        Assert.Equal("The principal must be at least 1 per month of the term.", exception.Message);
    }

    [Fact]
    public void Monthly_rate_is_a_twelfth_of_the_annual_percentage()
    {
        Assert.Equal(0.01m, TestData.Terms(rate: 12m).MonthlyRate);
        Assert.Equal(0m, TestData.Terms(rate: 0m).MonthlyRate);
    }

    [Fact]
    public void Due_dates_keep_the_start_day_where_the_month_has_it()
    {
        var terms = LoanTerms.Create(1_200m, 10m, 13, new DateOnly(2025, 1, 31));

        Assert.Equal(
            [new DateOnly(2025, 2, 28), new DateOnly(2025, 3, 31), new DateOnly(2025, 4, 30), new DateOnly(2026, 2, 28)],
            new[] { terms.DueDate(1), terms.DueDate(2), terms.DueDate(3), terms.DueDate(13) });
    }

    [Fact]
    public void Due_date_in_a_leap_year_uses_the_29th()
    {
        Assert.Equal(new DateOnly(2024, 2, 29), LoanTerms.Create(1_200m, 10m, 12, new DateOnly(2024, 1, 31)).DueDate(1));
    }

    [Fact]
    public void Maturity_is_the_due_date_of_the_last_instalment()
    {
        Assert.Equal(new DateOnly(2027, 1, 15), TestData.Terms(term: 24).MaturityDate);
    }
}
