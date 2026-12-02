using LoanDesk.Application.Abstractions;
using LoanDesk.Domain.Loans;
using LoanDesk.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace LoanDesk.IntegrationTests.Infrastructure;

/// <summary>Runs the API against its own SQLite file, migrated on start-up, with a controllable clock.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>A Monday. Loans in the tests mostly start on 10 January 2026, so two instalments have fallen due.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"loandesk-tests-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Time { get; } = new(StartTime);

    public RecordingEventHandler Events { get; } = new();

    protected virtual bool SeedSampleData => false;

    protected virtual bool ServicingJobEnabled => false;

    public TestApi Api(string actor = "tester")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Actor", actor);
        return new TestApi(client);
    }

    public async Task<T> WithDbContextAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }

        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:LoanDesk", $"Data Source={_databasePath}");
        builder.UseSetting("Database:SeedSampleData", SeedSampleData ? "true" : "false");
        builder.UseSetting("ServicingJob:Enabled", ServicingJobEnabled ? "true" : "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IDomainEventHandler<InstalmentDue>>(Events);
            services.AddSingleton<IDomainEventHandler<LoanInArrears>>(Events);
            services.AddSingleton<IDomainEventHandler<LoanSettled>>(Events);
        });
    }
}

public sealed class SeededApiFactory : ApiFactory
{
    protected override bool SeedSampleData => true;
}

public sealed class ScheduledJobApiFactory : ApiFactory
{
    protected override bool ServicingJobEnabled => true;
}
