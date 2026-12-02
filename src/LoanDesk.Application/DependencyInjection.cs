using LoanDesk.Application.Arrears;
using LoanDesk.Application.Audit;
using LoanDesk.Application.Borrowers;
using LoanDesk.Application.Loans;
using LoanDesk.Application.Payments;
using LoanDesk.Application.Servicing;
using Microsoft.Extensions.DependencyInjection;

namespace LoanDesk.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<BorrowerService>();
        services.AddScoped<LoanService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<ArrearsService>();
        services.AddScoped<ServicingService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
