using System.Net;
using LoanDesk.Application.Common;
using LoanDesk.Application.Loans;
using LoanDesk.Domain.Loans;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

public class LoanApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api("officer1");

    [Fact]
    public async Task New_loan_is_a_draft()
    {
        var borrower = await _api.CreateBorrowerAsync();

        var response = await _api.PostLoanAsync(borrower.Id, 7_500m, 9.5m, 18);

        var loan = await response.ReadAsync<LoanDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/loans/{loan.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((LoanStatus.Draft, 7_500m, 9.5m, 18, borrower.BorrowerNumber, "officer1"), (loan.Status, loan.Principal, loan.AnnualInterestRate, loan.TermMonths, loan.BorrowerNumber, loan.CreatedBy));
        Assert.Equal([LoanStatus.Active, LoanStatus.Cancelled], loan.AllowedTransitions);
        Assert.Null(loan.Balance);
    }

    [Fact]
    public async Task Invalid_terms_are_field_errors()
    {
        var borrower = await _api.CreateBorrowerAsync();

        var problem = await (await _api.PostLoanAsync(borrower.Id, 0m, 101m, 0)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("principal"));
        Assert.NotEmpty(problem.FieldErrors("annualInterestRate"));
        Assert.NotEmpty(problem.FieldErrors("termMonths"));
    }

    [Fact]
    public async Task Loan_needs_a_known_active_borrower()
    {
        var inactive = await _api.CreateBorrowerAsync();
        await _api.Client.PostAsync($"/api/borrowers/{inactive.Id}/deactivate", null);

        await (await _api.PostLoanAsync(999999)).ProblemAsync(HttpStatusCode.NotFound);
        var problem = await (await _api.PostLoanAsync(inactive.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("borrower_inactive", problem.Code());
    }

    [Fact]
    public async Task Draft_terms_can_be_changed()
    {
        var draft = await _api.DraftAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/loans/{draft.Id}", new UpdateLoanRequest(9_000m, 8m, 6, TestApi.LoanStart, "Equipment"))).ReadAsync<LoanDto>();

        Assert.Equal((9_000m, 8m, 6, "Equipment"), (updated.Principal, updated.AnnualInterestRate, updated.TermMonths, updated.Purpose));
    }

    [Fact]
    public async Task Active_loan_terms_cannot_be_changed()
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.Client.PutJsonAsync($"/api/loans/{loan.Id}", new UpdateLoanRequest(9_000m, 8m, 6, TestApi.LoanStart, null))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("loan_not_draft", problem.Code());
    }

    [Fact]
    public async Task Activation_stores_the_schedule()
    {
        var loan = await _api.ActiveLoanAsync();

        var schedule = await _api.ScheduleAsync(loan.Id);

        Assert.Equal((LoanStatus.Active, TestApi.Instalment, new DateOnly(2027, 1, 10), "officer1"), (loan.Status, loan.InstalmentAmount, loan.MaturityDate, loan.ActivatedBy));
        Assert.Equal(12, schedule.Instalments.Count);
        Assert.Equal((loan.Id, 12_000m), (schedule.LoanId, schedule.Instalments.Sum(i => i.Principal)));
        Assert.Equal(12_000m + schedule.TotalInterest, schedule.TotalRepayable);
        Assert.Equal(
            [InstalmentState.Overdue, InstalmentState.Overdue, InstalmentState.Upcoming],
            schedule.Instalments.Take(3).Select(i => i.State));
        Assert.Equal((120m, 946.19m), (schedule.Instalments[0].Interest, schedule.Instalments[0].Principal));
    }

    [Fact]
    public async Task Balance_of_a_new_active_loan_shows_the_arrears()
    {
        var loan = await _api.ActiveLoanAsync();

        var balance = loan.Balance!;

        Assert.Equal((12_000m, 2_132.38m, 34, 2), (balance.CapitalOutstanding, balance.ArrearsAmount, balance.DaysInArrears, balance.InstalmentsInArrears));
        Assert.Equal((new DateOnly(2026, 4, 10), TestApi.Instalment, 12), (balance.NextDueDate!.Value, balance.NextAmountDue!.Value, balance.InstalmentsRemaining));
    }

    [Fact]
    public async Task Loan_starting_more_than_thirty_days_ahead_cannot_be_activated()
    {
        var draft = await _api.DraftAsync(start: new DateOnly(2026, 4, 30));

        var problem = await (await _api.Client.PostAsync($"/api/loans/{draft.Id}/activate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("start_date_too_far", problem.Code());
        Assert.Equal("Loan " + draft.Id + " starts on 2026-04-30 and can be activated from 2026-03-31.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Activating_twice_is_an_invalid_transition()
    {
        var loan = await _api.ActiveLoanAsync();

        var problem = await (await _api.Client.PostAsync($"/api/loans/{loan.Id}/activate", null)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("invalid_status_transition", problem.Code());
    }

    [Fact]
    public async Task Draft_can_be_cancelled_with_a_reason()
    {
        var draft = await _api.DraftAsync();

        var missing = await (await _api.Client.PostJsonAsync($"/api/loans/{draft.Id}/cancel", new CancelLoanRequest(null))).ProblemAsync(HttpStatusCode.BadRequest);
        var cancelled = await (await _api.Client.PostJsonAsync($"/api/loans/{draft.Id}/cancel", new CancelLoanRequest("Borrower withdrew"))).ReadAsync<LoanDto>();

        Assert.Equal(["Required."], missing.FieldErrors("reason"));
        Assert.Equal((LoanStatus.Cancelled, "officer1", "Borrower withdrew"), (cancelled.Status, cancelled.CancelledBy, cancelled.CancellationReason));
    }

    [Fact]
    public async Task Active_loan_cannot_be_cancelled()
    {
        var loan = await _api.ActiveLoanAsync();

        await (await _api.Client.PostJsonAsync($"/api/loans/{loan.Id}/cancel", new CancelLoanRequest("Too late"))).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Draft_schedule_is_the_preview_of_its_terms()
    {
        var draft = await _api.DraftAsync();

        var schedule = await _api.ScheduleAsync(draft.Id);
        var preview = await _api.Client.GetOkAsync<ScheduleDto>("/api/loans/schedule-preview?principal=12000&annualInterestRate=12&termMonths=12&startDate=2026-01-10");

        Assert.Equal(draft.Id, schedule.LoanId);
        Assert.Null(preview.LoanId);
        Assert.Equal(preview.Instalments, schedule.Instalments);
        Assert.Equal((TestApi.Instalment, new DateOnly(2027, 1, 10)), (preview.InstalmentAmount, preview.MaturityDate!.Value));
    }

    [Fact]
    public async Task Preview_validates_the_terms()
    {
        var problem = await (await _api.Client.GetAsync("/api/loans/schedule-preview?principal=100&annualInterestRate=5&termMonths=120&startDate=2026-01-10")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be at least 1.00 per month of the term."], problem.FieldErrors("principal"));
    }

    [Fact]
    public async Task List_filters_by_borrower_status_dates_and_principal()
    {
        var borrower = await _api.CreateBorrowerAsync();
        var small = await _api.DraftAsync(borrower.Id, principal: 1_000m, start: new DateOnly(2026, 1, 5));
        var large = await _api.ActiveLoanAsync(borrower.Id, principal: 50_000m, start: new DateOnly(2026, 2, 5));

        var all = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>($"/api/loans?borrowerId={borrower.Id}");
        var active = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>($"/api/loans?borrowerId={borrower.Id}&status=Active");
        var february = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>($"/api/loans?borrowerId={borrower.Id}&startedFrom=2026-02-01&startedTo=2026-02-28");
        var cheap = await _api.Client.GetOkAsync<PagedResult<LoanSummaryDto>>($"/api/loans?borrowerId={borrower.Id}&minPrincipal=500&maxPrincipal=1000");

        Assert.Equal([large.Id, small.Id], all.Items.Select(l => l.Id));
        Assert.Equal(large.Id, Assert.Single(active.Items).Id);
        Assert.Equal(large.Id, Assert.Single(february.Items).Id);
        Assert.Equal(small.Id, Assert.Single(cheap.Items).Id);
        Assert.Equal(50_000m, all.Items[0].CapitalOutstanding);
    }

    [Fact]
    public async Task Invalid_list_query_is_a_validation_error()
    {
        var problem = await (await _api.Client.GetAsync("/api/loans?minPrincipal=10&maxPrincipal=5&startedFrom=2026-02-01&startedTo=2026-01-01")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("maxPrincipal"));
        Assert.NotEmpty(problem.FieldErrors("startedTo"));
    }

    [Fact]
    public async Task Unknown_loan_is_not_found()
    {
        await (await _api.Client.GetAsync("/api/loans/999999")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.PostAsync("/api/loans/999999/activate", null)).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync("/api/loans/999999/schedule")).ProblemAsync(HttpStatusCode.NotFound);
    }
}
