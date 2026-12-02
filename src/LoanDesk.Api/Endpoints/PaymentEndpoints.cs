using LoanDesk.Application.Arrears;
using LoanDesk.Application.Payments;

namespace LoanDesk.Api.Endpoints;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/loans/{loanId:int}").WithTags("Payments");

        group.MapGet("/payments", (int loanId, [AsParameters] PaymentQuery query, PaymentService service, CancellationToken ct) =>
            service.ListAsync(loanId, query, ct));

        group.MapGet("/payments/{paymentId:int}", (int loanId, int paymentId, PaymentService service, CancellationToken ct) =>
            service.GetAsync(loanId, paymentId, ct));

        group.MapPost("/payments", async (int loanId, RecordPaymentRequest request, PaymentService service, CancellationToken ct) =>
        {
            var receipt = await service.RecordAsync(loanId, request, ct);
            return TypedResults.Created($"/api/loans/{loanId}/payments/{receipt.Payment.Id}", receipt);
        });

        group.MapGet("/settlement-quote", (int loanId, [AsParameters] SettlementQuoteQuery query, PaymentService service, CancellationToken ct) =>
            service.QuoteSettlementAsync(loanId, query, ct));

        group.MapGet("/statement", (int loanId, [AsParameters] StatementQuery query, PaymentService service, CancellationToken ct) =>
            service.StatementAsync(loanId, query, ct));

        app.MapGet("/api/arrears", ([AsParameters] ArrearsQuery query, ArrearsService service, CancellationToken ct) =>
            service.ReportAsync(query, ct))
            .WithTags("Arrears");

        return app;
    }
}
