using LoanDesk.Application.Servicing;
using LoanDesk.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LoanDesk.Infrastructure.Jobs;

public sealed class ServicingJobOptions
{
    public const string SectionName = "ServicingJob";

    public bool Enabled { get; set; } = true;

    /// <summary>How often the job checks whether today's review has run.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Runs the daily loan review once a day: it checks on start-up and then at a fixed interval, and
/// skips the day when a scheduled review has already run.
/// </summary>
public sealed partial class DailyServicingJob(
    IServiceScopeFactory scopeFactory,
    IOptions<ServicingJobOptions> options,
    TimeProvider timeProvider,
    ILogger<DailyServicingJob> logger) : BackgroundService
{
    /// <summary>Runs today's review if it is due and returns it, or null when it had already run.</summary>
    public async Task<ServicingRunDto?> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<ServicingService>().RunDueAsync(SystemUser.ActorName, cancellationToken);
            if (run is not null)
            {
                LogRun(run.RunDate, run.LoansReviewed, run.InstalmentsFallenDue, run.LoansEnteredArrears);
            }

            return run;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception);
            return null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try
            {
                await Task.Delay(options.Value.CheckInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily servicing job is disabled")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Reviewed loans for {RunDate}: {Loans} loans, {FallenDue} instalments fell due, {EnteredArrears} loans entered arrears")]
    private partial void LogRun(DateOnly runDate, int loans, int fallenDue, int enteredArrears);

    [LoggerMessage(Level = LogLevel.Error, Message = "Daily servicing job failed")]
    private partial void LogFailed(Exception exception);
}
