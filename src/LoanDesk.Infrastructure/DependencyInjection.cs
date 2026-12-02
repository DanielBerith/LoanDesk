using LoanDesk.Application.Abstractions;
using LoanDesk.Infrastructure.Events;
using LoanDesk.Infrastructure.Jobs;
using LoanDesk.Infrastructure.Persistence;
using LoanDesk.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LoanDesk.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "LoanDesk";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<ServicingJobOptions>(configuration.GetSection(ServicingJobOptions.SectionName));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        services.AddSingleton<DailyServicingJob>();
        services.AddHostedService(provider => provider.GetRequiredService<DailyServicingJob>());
        return services;
    }
}
