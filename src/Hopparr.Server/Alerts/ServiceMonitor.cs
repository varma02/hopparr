using System.Net;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Alerts;

public enum ServiceStatus { Ok, Refused, Unreachable }

/// <summary>
/// Carries every call to one service and alerts once when it refuses Hopparr's credentials or stays away. To callers,
/// both are an <see cref="HttpRequestException"/> without a status code: worth trying again later.
/// </summary>
public sealed class ServiceMonitor(
    string service, StatusStore statuses, AlertText alertText, TimeProvider clock, HttpMessageHandler http)
    : DelegatingHandler(http)
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Longer than a restart or an update takes.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(30);

    private readonly Lock gate = new();
    private ServiceStatus status = statuses.Get<ServiceStatus>(service);
    private Outage? outage;

    /// <summary>Failures that follow each other without a success in between.</summary>
    private sealed record Outage(DateTimeOffset Start, DateTimeOffset LastFailure);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(AnswerTimeout, clock);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, ct);
        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, either.Token);
        }
        catch (HttpRequestException)
        {
            ReportFailure();
            throw;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            ReportFailure();
            throw new HttpRequestException($"{service} did not answer in time");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            response.Dispose();
            Change(ServiceStatus.Refused, alertText.CredentialsRefused(service));
            throw new HttpRequestException($"{service} refused Hopparr's credentials");
        }
        if (response.StatusCode >= HttpStatusCode.InternalServerError)
        {
            response.Dispose();
            ReportFailure();
            throw new HttpRequestException($"{service} answered with error {(int)response.StatusCode}");
        }
        Change(ServiceStatus.Ok, alert: null);
        return response;
    }

    private void ReportFailure()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            // Nobody asked for a while, so nothing is known about the time in between.
            if (outage is null || now - outage.LastFailure > Patience) outage = new Outage(now, now);
            outage = outage with { LastFailure = now };
            if (now - outage.Start >= Patience) Save(ServiceStatus.Unreachable, alertText.Unreachable(service));
        }
    }

    private void Change(ServiceStatus next, string? alert)
    {
        lock (gate)
        {
            outage = null;
            Save(next, alert);
        }
    }

    private void Save(ServiceStatus next, string? alert)
    {
        if (next == status) return;
        statuses.Set(service, next, alert);
        status = next;
    }
}
