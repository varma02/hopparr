using System.Net;
using Hopparr.Server.Api;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Alerts;

public sealed class DiscordClient(HttpClient http, AccountStore accounts, AlertStore alerts, TimeProvider clock)
{
    /// <summary>Alerts wait for as long as no webhook is set.</summary>
    public async Task SendAlertsAsync(CancellationToken ct)
    {
        while (accounts.GetDiscordWebhook() is not null && alerts.Next() is { } alert)
        {
            await SendAsync(alert.Text, ct);
            alerts.Remove(alert.Id);
        }
    }

    /// <summary>Waits and tries again for as long as Discord asks for a pause.</summary>
    public async Task SendAsync(string text, CancellationToken ct)
    {
        while (true)
        {
            // Whoever knows this address can post, so it is never logged.
            var webhook = accounts.GetDiscordWebhook() ?? throw new ApiException(ErrorCode.DiscordWebhookMissing);
            using var response = await http.PostAsJsonAsync(
                webhook, new { content = text, allowed_mentions = new { parse = Array.Empty<string>() } }, ct);
            if (response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                response.EnsureSuccessStatusCode();
                return;
            }
            await Task.Delay(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1), clock, ct);
        }
    }
}
