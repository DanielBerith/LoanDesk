using System.Net;
using LoanDesk.Application.Arrears;
using LoanDesk.Domain.Loans;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

public class ArrearsApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    /// <summary>One borrower with a loan 34 days behind, one 6 days behind and one up to date.</summary>
    private async Task<(int BorrowerId, int Older, int Newer, int UpToDate)> BorrowerWithLoansAsync()
    {
        var borrower = await _api.CreateBorrowerAsync();
        var older = await _api.ActiveLoanAsync(borrower.Id);
        var newer = await _api.ActiveLoanAsync(borrower.Id, start: new DateOnly(2026, 2, 10));
        var upToDate = await _api.ActiveLoanAsync(borrower.Id, start: new DateOnly(2026, 2, 16));
        await _api.PayAsync(upToDate.Id, TestApi.Instalment);
        return (borrower.Id, older.Id, newer.Id, upToDate.Id);
    }

    private Task<ArrearsReportDto> ReportAsync(int borrowerId, string query = "") =>
        _api.Client.GetOkAsync<ArrearsReportDto>($"/api/arrears?borrowerId={borrowerId}&{query}");

    [Fact]
    public async Task Loans_behind_are_listed_most_days_first()
    {
        var (borrowerId, older, newer, _) = await BorrowerWithLoansAsync();

        var report = await ReportAsync(borrowerId);

        Assert.Equal([older, newer], report.Loans.Items.Select(l => l.LoanId));
        var first = report.Loans.Items[0];
        Assert.Equal((2_132.38m, 230.54m, 1_901.84m, 2, TestApi.FirstDue, 34, ArrearsBucket.Days31To60), (first.ArrearsAmount, first.InterestInArrears, first.CapitalInArrears, first.InstalmentsInArrears, first.OldestDueDate, first.DaysInArrears, first.Bucket));
        Assert.Equal((6, ArrearsBucket.Days1To30, TestApi.Instalment), (report.Loans.Items[1].DaysInArrears, report.Loans.Items[1].Bucket, report.Loans.Items[1].ArrearsAmount));
    }

    [Fact]
    public async Task Report_totals_the_buckets()
    {
        var (borrowerId, _, _, _) = await BorrowerWithLoansAsync();

        var report = await ReportAsync(borrowerId);

        Assert.Equal((TestApi.Today, 2, 3_198.57m), (report.AsOf, report.LoansInArrears, report.TotalInArrears));
        Assert.Equal(
            [(ArrearsBucket.Days1To30, 1, TestApi.Instalment), (ArrearsBucket.Days31To60, 1, 2_132.38m), (ArrearsBucket.Days61To90, 0, 0m), (ArrearsBucket.Over90Days, 0, 0m)],
            report.Buckets.Select(b => (b.Bucket, b.Loans, b.Amount)));
    }

    [Fact]
    public async Task Bucket_and_minimum_days_filter_the_list()
    {
        var (borrowerId, older, newer, _) = await BorrowerWithLoansAsync();

        var recent = await ReportAsync(borrowerId, "bucket=Days1To30");
        var longer = await ReportAsync(borrowerId, "minDaysInArrears=10");

        Assert.Equal(newer, Assert.Single(recent.Loans.Items).LoanId);
        Assert.Equal(older, Assert.Single(longer.Loans.Items).LoanId);
    }

    [Fact]
    public async Task Future_date_shows_what_will_be_behind_if_nothing_is_paid()
    {
        var (borrowerId, older, _, upToDate) = await BorrowerWithLoansAsync();

        var report = await ReportAsync(borrowerId, "asOf=2026-04-17");

        var first = report.Loans.Items[0];
        Assert.Equal((older, 66, 3, ArrearsBucket.Days61To90), (first.LoanId, first.DaysInArrears, first.InstalmentsInArrears, first.Bucket));
        Assert.Contains(report.Loans.Items, l => l.LoanId == upToDate);
    }

    [Fact]
    public async Task Paying_the_arrears_takes_a_loan_off_the_list()
    {
        var (borrowerId, older, newer, _) = await BorrowerWithLoansAsync();

        await _api.PayAsync(older, 2_132.38m);

        Assert.Equal(newer, Assert.Single((await ReportAsync(borrowerId)).Loans.Items).LoanId);
    }

    [Fact]
    public async Task Report_pages_the_loans_but_totals_all_of_them()
    {
        var (borrowerId, _, newer, _) = await BorrowerWithLoansAsync();

        var page = await ReportAsync(borrowerId, "pageSize=1&page=2");

        Assert.Equal(newer, Assert.Single(page.Loans.Items).LoanId);
        Assert.Equal((2, 2), (page.Loans.TotalCount, page.LoansInArrears));
    }

    [Fact]
    public async Task Past_dates_and_unknown_buckets_are_refused()
    {
        var problem = await (await _api.Client.GetAsync("/api/arrears?asOf=2026-03-15&minDaysInArrears=0")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("asOf"));
        Assert.NotEmpty(problem.FieldErrors("minDaysInArrears"));
        Assert.Equal(HttpStatusCode.BadRequest, (await _api.Client.GetAsync("/api/arrears?bucket=Days5")).StatusCode);
    }
}
