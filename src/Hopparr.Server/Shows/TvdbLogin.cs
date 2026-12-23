using System.Net;
using System.Net.Http.Headers;

namespace Hopparr.Server.Shows;

/// <summary>
/// Adds TVDB's bearer token to every call, and gets a new one when TVDB does not accept it any more, after about a month. Stands
/// below the <see cref="Alerts.ServiceMonitor"/>, which would report the expired token as refused credentials.
/// </summary>
public sealed class TvdbLogin(string apiKey, HttpMessageHandler http) : DelegatingHandler(http)
{
    private static readonly Uri LoginAddress = new(TvdbClient.BaseAddress, "login");

    private readonly SemaphoreSlim login = new(1);
    private string? token;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var used = token;
        if (used is not null)
        {
            var response = await SendAsync(request, used, ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized) return response;
            response.Dispose();
        }

        await login.WaitAsync(ct);
        try
        {
            if (token == used)
            {
                using var loginRequest = new HttpRequestMessage(HttpMethod.Post, LoginAddress)
                {
                    Content = JsonContent.Create(new { apikey = apiKey }),
                };
                var response = await base.SendAsync(loginRequest, ct);
                // The caller sees why TVDB refuses the login.
                if (!response.IsSuccessStatusCode) return response;
                using (response)
                    token = (await response.Content.ReadFromJsonAsync<LoginAnswer>(ct))!.Data.Token;
            }
        }
        finally
        {
            login.Release();
        }
        return await SendAsync(request, token!, ct);
    }

    private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string bearer, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return base.SendAsync(request, ct);
    }

    private sealed record LoginAnswer(LoginData Data);

    private sealed record LoginData(string Token);
}
