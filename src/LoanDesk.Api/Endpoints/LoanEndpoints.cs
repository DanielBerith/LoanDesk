using LoanDesk.Application.Loans;

namespace LoanDesk.Api.Endpoints;

public static class LoanEndpoints
{
    public static IEndpointRouteBuilder MapLoanEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/loans").WithTags("Loans");

        group.MapGet("/", ([AsParameters] LoanQuery query, LoanService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, LoanService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapGet("/schedule-preview", ([AsParameters] SchedulePreviewQuery query, LoanService service) =>
            service.Preview(query));

        group.MapPost("/", async (CreateLoanRequest request, LoanService service, CancellationToken ct) =>
        {
            var loan = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/loans/{loan.Id}", loan);
        });

        group.MapPut("/{id:int}", (int id, UpdateLoanRequest request, LoanService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        group.MapPost("/{id:int}/activate", (int id, LoanService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        group.MapPost("/{id:int}/cancel", (int id, CancelLoanRequest request, LoanService service, CancellationToken ct) =>
            service.CancelAsync(id, request, ct));

        group.MapGet("/{id:int}/schedule", (int id, LoanService service, CancellationToken ct) =>
            service.ScheduleAsync(id, ct));

        return app;
    }
}
