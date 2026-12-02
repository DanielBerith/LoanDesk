using System.Net;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Common;
using LoanDesk.IntegrationTests.Infrastructure;

namespace LoanDesk.IntegrationTests;

public class BorrowerApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Created_borrower_is_active_and_has_a_location()
    {
        var response = await _api.Client.PostJsonAsync("/api/borrowers", new CreateBorrowerRequest("b-501", "Borrower 501", "Borrower501@Example.com"));

        var borrower = await response.ReadAsync<BorrowerDto>(HttpStatusCode.Created);
        Assert.Equal($"/api/borrowers/{borrower.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(("B-501", "borrower501@example.com", true), (borrower.BorrowerNumber, borrower.Email, borrower.IsActive));
        Assert.Equal(borrower, await _api.Client.GetOkAsync<BorrowerDto>($"/api/borrowers/{borrower.Id}"));
    }

    [Fact]
    public async Task Missing_fields_are_reported_together()
    {
        var problem = await (await _api.Client.PostJsonAsync("/api/borrowers", new CreateBorrowerRequest(null, null, "bad"))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], problem.FieldErrors("borrowerNumber"));
        Assert.Equal(["Required."], problem.FieldErrors("displayName"));
        Assert.Equal(["Must be a valid email address."], problem.FieldErrors("email"));
    }

    [Fact]
    public async Task Numbers_and_emails_are_unique()
    {
        var existing = await _api.CreateBorrowerAsync();

        var sameNumber = await _api.Client.PostJsonAsync("/api/borrowers", new CreateBorrowerRequest(existing.BorrowerNumber.ToLowerInvariant(), "Other", "other502@example.com"));
        var sameEmail = await _api.Client.PostJsonAsync("/api/borrowers", new CreateBorrowerRequest(TestApi.UniqueCode("B"), "Other", existing.Email.ToUpperInvariant()));

        await sameNumber.ProblemAsync(HttpStatusCode.Conflict);
        await sameEmail.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Update_changes_name_and_email_but_not_to_a_used_email()
    {
        var first = await _api.CreateBorrowerAsync();
        var second = await _api.CreateBorrowerAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/borrowers/{second.Id}", new UpdateBorrowerRequest("Borrower Renamed", "renamed503@example.com"))).ReadAsync<BorrowerDto>();
        var clash = await _api.Client.PutJsonAsync($"/api/borrowers/{second.Id}", new UpdateBorrowerRequest("Borrower Renamed", first.Email));

        Assert.Equal(("Borrower Renamed", "renamed503@example.com"), (updated.DisplayName, updated.Email));
        await clash.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Borrower_with_an_open_loan_cannot_be_deactivated()
    {
        var borrower = await _api.CreateBorrowerAsync();
        await _api.DraftAsync(borrower.Id);

        var problem = await (await _api.Client.PostAsync($"/api/borrowers/{borrower.Id}/deactivate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("borrower_has_open_loans", problem.Code());
    }

    [Fact]
    public async Task Borrower_whose_loans_are_closed_can_be_deactivated_and_activated()
    {
        var borrower = await _api.CreateBorrowerAsync();
        var draft = await _api.DraftAsync(borrower.Id);
        await _api.Client.PostJsonAsync($"/api/loans/{draft.Id}/cancel", new { reason = "Withdrawn" });

        var inactive = await (await _api.Client.PostAsync($"/api/borrowers/{borrower.Id}/deactivate", null)).ReadAsync<BorrowerDto>();
        var again = await (await _api.Client.PostAsync($"/api/borrowers/{borrower.Id}/deactivate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var active = await (await _api.Client.PostAsync($"/api/borrowers/{borrower.Id}/activate", null)).ReadAsync<BorrowerDto>();

        Assert.False(inactive.IsActive);
        Assert.Equal("borrower_already_inactive", again.Code());
        Assert.True(active.IsActive);
    }

    [Fact]
    public async Task List_searches_filters_and_pages()
    {
        var first = await _api.CreateBorrowerAsync();
        var second = await _api.CreateBorrowerAsync();
        await _api.Client.PostAsync($"/api/borrowers/{second.Id}/deactivate", null);

        var found = await _api.Client.GetOkAsync<PagedResult<BorrowerDto>>($"/api/borrowers?search={first.BorrowerNumber[1..].ToLowerInvariant()}");
        var inactive = await _api.Client.GetOkAsync<PagedResult<BorrowerDto>>("/api/borrowers?isActive=false&pageSize=100");
        var page = await _api.Client.GetOkAsync<PagedResult<BorrowerDto>>("/api/borrowers?pageSize=1&page=2");

        Assert.Equal(first.Id, Assert.Single(found.Items).Id);
        Assert.Contains(inactive.Items, b => b.Id == second.Id);
        Assert.DoesNotContain(inactive.Items, b => b.Id == first.Id);
        Assert.Single(page.Items);
        Assert.True(page.HasPreviousPage);
    }

    [Fact]
    public async Task Unknown_borrower_is_not_found()
    {
        var problem = await (await _api.Client.GetAsync("/api/borrowers/999999")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("Borrower 999999 was not found.", problem.GetProperty("detail").GetString());
    }
}
