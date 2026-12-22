using System.Net;

namespace Hopparr.Server.Alerts;

/// <param name="webhook">Whoever knows this address can post, so it is never logged.</param>
public sealed class DiscordClient(HttpClient http, Uri webhook, TimeProvider clock)
{
    /// <summary>Waits and tries again for as long as Discord asks for a pause.</summary>
    public async Task SendAsync(string text, CancellationToken ct)
    {
        while (true)
        {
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
