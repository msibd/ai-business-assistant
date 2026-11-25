using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.Infrastructure.Jobs;

public sealed class WorkerOptions
{
    public const string SectionName = "Workers";

    /// <summary>Run the job worker in this process (API + worker in one container for the MVP).</summary>
    public bool Enabled { get; set; } = true;

    public int PollMilliseconds { get; set; } = 1000;

    public int BatchSize { get; set; } = 10;
}

/// <summary>
/// Claims due jobs with FOR UPDATE SKIP LOCKED (several workers never take the same job; a crashed worker's
/// lease expires after 2 minutes) and runs each in its own DI scope with its tenant set.
/// </summary>
internal sealed partial class JobRunner(IServiceScopeFactory scopes, ILogger<JobRunner> logger, IOptions<WorkerOptions> options)
{
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}";

    /// <summary>Runs all currently due jobs once. Returns how many were claimed.</summary>
    public async Task<int> RunDueJobsAsync(CancellationToken ct)
    {
        List<Guid> ids;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            ids = await db.Database.SqlQuery<Guid>($"""
                UPDATE jobs SET status = 'running', attempts = attempts + 1, locked_by = {_workerId},
                                locked_until = now() + interval '2 minutes'
                WHERE id IN (
                    SELECT id FROM jobs
                    WHERE (status = 'pending' AND run_after <= now())
                       OR (status = 'running' AND locked_until < now())
                    ORDER BY run_after
                    LIMIT {options.Value.BatchSize}
                    FOR UPDATE SKIP LOCKED)
                RETURNING id AS "Value"
                """).ToListAsync(ct);
        }

        foreach (var id in ids)
        {
            await RunOneAsync(id, ct);
        }

        return ids.Count;
    }

    private async Task RunOneAsync(Guid jobId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var clock = services.GetRequiredService<TimeProvider>();
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId, ct);
        if (job.OrganizationId is { } orgId)
        {
            services.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
        }

        var handler = services.GetServices<IJobHandler>().FirstOrDefault(h => h.Type == job.Type);
        try
        {
            if (handler is null)
            {
                throw new InvalidOperationException($"No handler for job type '{job.Type}'.");
            }

            await handler.HandleAsync(job, ct);
            job.Succeeded(clock.GetUtcNow());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogJobFailed(logger, ex, job.Type, job.Id, job.Attempts);
            db.ChangeTracker.Clear(); // drop the handler's half-done changes
            db.Jobs.Attach(job);
            job.Failed($"{ex.GetType().Name}: {ex.Message}", clock.GetUtcNow());
        }

        await db.SaveChangesAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Type} {JobId} failed on attempt {Attempt}")]
    private static partial void LogJobFailed(ILogger logger, Exception exception, string type, Guid jobId, short attempt);
}

/// <summary>Polls for due jobs while the app runs (disabled with Workers:Enabled=false, e.g. in tests).</summary>
internal sealed partial class JobWorker(JobRunner runner, IOptions<WorkerOptions> options, ILogger<JobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await runner.RunDueJobsAsync(stoppingToken) > 0)
                {
                    continue; // more may be waiting
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPollFailed(logger, ex);
            }

            await Task.Delay(options.Value.PollMilliseconds, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job polling failed; retrying")]
    private static partial void LogPollFailed(ILogger logger, Exception exception);
}
