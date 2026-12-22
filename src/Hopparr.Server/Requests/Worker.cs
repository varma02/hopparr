using Hopparr.Server.Alerts;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <summary>
/// Looks for due work every few seconds. Only the database is asked; other services are contacted when something is
/// due. Searches and downloads run apart, so that a slow site does not hold up a finished download.
/// </summary>
public sealed class Worker(
    RequestWorkflow workflow, AlertStore alerts, DiscordClient discord, TimeProvider clock, ILogger<Worker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PauseAfterError = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        RepeatAsync(ct => workflow.RunDueAsync([RequestStatus.Searching, RequestStatus.NotFound], ct), stoppingToken),
        RepeatAsync(ct => workflow.RunDueAsync([RequestStatus.Downloading, RequestStatus.Importing], ct), stoppingToken),
        RepeatAsync(SendAlertsAsync, stoppingToken));

    private async Task SendAlertsAsync(CancellationToken ct)
    {
        foreach (var (id, text) in alerts.GetAll())
        {
            await discord.SendAsync(text, ct);
            alerts.Remove(id);
        }
    }

    private async Task RepeatAsync(Func<CancellationToken, Task> work, CancellationToken ct)
    {
        await Task.Yield(); // Lets the server start while the first round runs.
        while (!ct.IsCancellationRequested)
        {
            var pause = Interval;
            try
            {
                await work(ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogError(e, "Background work failed");
                pause = PauseAfterError;
            }
            await Task.Delay(pause, clock, ct);
        }
    }
}
