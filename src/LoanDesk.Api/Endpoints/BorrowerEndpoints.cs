using LoanDesk.Application.Borrowers;

namespace LoanDesk.Api.Endpoints;

public static class BorrowerEndpoints
{
    public static IEndpointRouteBuilder MapBorrowerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/borrowers").WithTags("Borrowers");

        group.MapGet("/", ([AsParameters] BorrowerQuery query, BorrowerService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, BorrowerService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (CreateBorrowerRequest request, BorrowerService service, CancellationToken ct) =>
        {
            var borrower = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/borrowers/{borrower.Id}", borrower);
        });

        group.MapPut("/{id:int}", (int id, UpdateBorrowerRequest request, BorrowerService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        group.MapPost("/{id:int}/deactivate", (int id, BorrowerService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        group.MapPost("/{id:int}/activate", (int id, BorrowerService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        return app;
    }
}
