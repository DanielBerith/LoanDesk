using System.Net;
using LoanDesk.Application.Common;
using LoanDesk.Application.Loans;
using LoanDesk.Application.Servicing;
using LoanDesk.Domain.Loans;
using LoanDesk.Domain.Servicing;
using LoanDesk.Infrastructure.Jobs;
using LoanDesk.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace LoanDesk.IntegrationTests;

public class ServicingApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("officer9");

    [Fact]
    public async Task Run_reviews_active_loans_and_records_the_totals()
    {
        await _api.ActiveLoanAsync();
        await _api.DraftAsync();

        var response = await _api.Client.PostAsync("/api/servicing/run", null);

        var run = await response.ReadAsync<ServicingRunDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/servicing/runs/{run.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((TestApi.Today, ServicingTrigger.Manual, "officer9"), (run.RunDate, run.Trigger, run.RunBy));
        Assert.True(run.LoansReviewed >= 1);
        Assert.True(run.LoansInArrears >= 1);
        Assert.True(run.AmountInArrears >= 2_132.38m);
    }

    [Fact]
    public async Task Events_are_raised_once_however_often_the_review_runs()
    {
        var loan = await _api.ActiveLoanAsync();

        await _api.RunServicingAsync();
        await _api.RunServicingAsync();

        var due = factory.Events.Received<InstalmentDue>().Where(e => e.LoanId == loan.Id).ToList();
        Assert.Equal([(1, TestApi.FirstDue), (2, TestApi.SecondDue)], due.Select(e => (e.InstalmentNumber, e.DueDate)));
        var arrears = Assert.Single(factory.Events.Received<LoanInArrears>(), e => e.LoanId == loan.Id);
        Assert.Equal((2_132.38m, TestApi.FirstDue, 34), (arrears.ArrearsAmount, arrears.OldestDueDate, arrears.DaysInArrears));
    }

    [Fact]
    public async Task Loan_paid_up_to_date_raises_no_arrears()
    {
        var loan = await _api.ActiveLoanAsync(start: new DateOnly(2026, 2, 16));
        await _api.PayAsync(loan.Id, TestApi.Instalment);

        await _api.RunServicingAsync();

        Assert.DoesNotContain(factory.Events.Received<InstalmentDue>(), e => e.LoanId == loan.Id);
        Assert.DoesNotContain(factory.Events.Received<LoanInArrears>(), e => e.LoanId == loan.Id);
    }

    [Fact]
    public async Task Loans_flagged_in_arrears_can_be_listed_until_paid()
    {
        var loan = await _api.ActiveLoanAsync();
        await _api.RunServicingAsync();

        var flagged = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>($"/api/loans?borrowerId={loan.BorrowerId}&inArrears=true");
        await _api.PayAsync(loan.Id, 2_132.38m);
        var cleared = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>($"/api/loans?borrowerId={loan.BorrowerId}&inArrears=false");

        Assert.Equal(TestApi.FirstDue, Assert.Single(flagged.Items).ArrearsSince);
        Assert.Equal(loan.Id, Assert.Single(cleared.Items).Id);
    }

    [Fact]
    public async Task Runs_can_be_listed_filtered_and_read()
    {
        var run = await _api.RunServicingAsync();

        var manual = await _api.Client.GetOkAsync<PagedResult<ServicingRunDto>>("/api/servicing/runs?trigger=Manual&from=2026-03-16&to=2026-03-16");
        var scheduled = await _api.Client.GetOkAsync<PagedResult<ServicingRunDto>>("/api/servicing/runs?trigger=Scheduled");

        Assert.Contains(manual.Items, r => r.Id == run.Id);
        Assert.Empty(scheduled.Items);
        Assert.Equal(run, await _api.Client.GetOkAsync<ServicingRunDto>($"/api/servicing/runs/{run.Id}"));
        await (await _api.Client.GetAsync("/api/servicing/runs/999999")).ProblemAsync(HttpStatusCode.NotFound);
    }
}

public class ServicingJobTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Job_runs_once_a_day()
    {
        var api = factory.Api();
        var loan = await api.ActiveLoanAsync();
        var job = factory.Services.GetRequiredService<DailyServicingJob>();

        var first = await job.RunOnceAsync(CancellationToken.None);
        var sameDay = await job.RunOnceAsync(CancellationToken.None);
        factory.Time.Advance(TimeSpan.FromDays(26));
        var later = await job.RunOnceAsync(CancellationToken.None);

        Assert.NotNull(first);
        Assert.Null(sameDay);
        Assert.Equal((new DateOnly(2026, 4, 11), "system", ServicingTrigger.Scheduled), (later!.RunDate, later.RunBy, later.Trigger));
        Assert.Equal(1, later.InstalmentsFallenDue);
        Assert.Contains(factory.Events.Received<InstalmentDue>(), e => e.LoanId == loan.Id && e.InstalmentNumber == 3);
    }
}

public class ScheduledServicingJobTests(ScheduledJobApiFactory factory) : IClassFixture<ScheduledJobApiFactory>
{
    [Fact]
    public async Task Enabled_job_reviews_loans_on_start_up()
    {
        var api = factory.Api();
        PagedResult<ServicingRunDto>? runs = null;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            runs = await api.Client.GetOkAsync<PagedResult<ServicingRunDto>>("/api/servicing/runs?trigger=Scheduled");
            if (runs.TotalCount > 0)
            {
                break;
            }

            await Task.Delay(100);
        }

        Assert.Equal(TestApi.Today, Assert.Single(runs!.Items).RunDate);
    }
}
