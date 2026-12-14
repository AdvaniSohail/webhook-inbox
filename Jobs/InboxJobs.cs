using WebhookInbox.Inbox;

namespace WebhookInbox.Jobs;

public sealed class JobSettings
{
    public TimeSpan ReminderInterval { get; init; } = TimeSpan.FromHours(1);
    public TimeSpan SummaryInterval { get; init; } = TimeSpan.FromDays(1);
    public TimeSpan ReviewAge { get; init; } = TimeSpan.FromMinutes(30);

    public static JobSettings FromConfiguration(IConfiguration configuration)
    {
        var defaults = new JobSettings();
        return new JobSettings
        {
            ReminderInterval = Read("ReminderInterval", defaults.ReminderInterval),
            SummaryInterval = Read("SummaryInterval", defaults.SummaryInterval),
            ReviewAge = Read("ReviewAge", defaults.ReviewAge)
        };

        TimeSpan Read(string name, TimeSpan fallback) =>
            TimeSpan.TryParse(configuration["Jobs:" + name], System.Globalization.CultureInfo.InvariantCulture, out var value) &&
            value >= TimeSpan.FromSeconds(1) && value <= TimeSpan.FromDays(30) ? value : fallback;
    }
}

public sealed class InboxJobs(IReceiptStore store, JobSettings settings, TimeProvider clock,
    ILogger<InboxJobs> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        RunAsync("Review reminders", settings.ReminderInterval, SendReminderAsync, stoppingToken),
        RunAsync("Delivery summary", settings.SummaryInterval, WriteSummaryAsync, stoppingToken));

    private async Task RunAsync(string name, TimeSpan interval, Func<CancellationToken, Task> job, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try { await job(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { logger.LogWarning(ex, "Inbox job {Job} failed. It will retry on the next run.", name); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task SendReminderAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var counts = await store.CountAsync(now, now - settings.ReviewAge, ct);
        if (counts.Overdue > 0)
            logger.LogInformation("Review reminder: {Overdue} webhook deliveries are awaiting review.", counts.Overdue);
    }

    private async Task WriteSummaryAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var counts = await store.CountAsync(now - TimeSpan.FromDays(1), now - settings.ReviewAge, ct);
        logger.LogInformation("24-hour delivery summary: {Received} received, {Reviewed} reviewed, {Overdue} currently overdue.",
            counts.Received, counts.Reviewed, counts.Overdue);
    }
}
