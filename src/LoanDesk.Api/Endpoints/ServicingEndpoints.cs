using LoanDesk.Application.Audit;
using LoanDesk.Application.Servicing;

namespace LoanDesk.Api.Endpoints;

public static class ServicingEndpoints
{
    public static IEndpointRouteBuilder MapServicingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/servicing").WithTags("Servicing");

        group.MapPost("/run", async (ServicingService service, CancellationToken ct) =>
        {
            var run = await service.RunAsync(ct);
            return TypedResults.Created($"/api/servicing/runs/{run.Id}", run);
        });

        group.MapGet("/runs", ([AsParameters] ServicingRunQuery query, ServicingService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/runs/{id:int}", (int id, ServicingService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        app.MapGroup("/api/audit")
            .WithTags("Audit")
            .MapGet("/", ([AsParameters] AuditQuery query, AuditService service, CancellationToken ct) =>
                service.ListAsync(query, ct));

        return app;
    }
}
