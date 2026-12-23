using System.Net;
using Hopparr.Server.Downloads;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Api;

public static class ErrorAnswers
{
    /// <summary>Middleware that turns exceptions into a <see cref="RequestRefusal"/> or an <see cref="ApiError"/>. Unknown ones stay a plain 500.</summary>
    public static async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (RequestRefusedException e)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(new RequestRefusal(e.Reason));
        }
        catch (Exception e) when (CodeOf(e, context) is { } code)
        {
            if (e is not ApiException)
            {
                context.RequestServices.GetRequiredService<ILogger<ApiError>>()
                    .LogWarning("{Path} failed: {Reason}", context.Request.Path, e.Message);
            }
            context.Response.StatusCode = (int)StatusOf(code);
            await context.Response.WriteAsJsonAsync(new ApiError(code));
        }
    }

    private static ErrorCode? CodeOf(Exception e, HttpContext context) => e switch
    {
        ApiException error => error.Code,
        BadHttpRequestException => ErrorCode.InvalidInput,
        SiteLoginRequiredException => ErrorCode.SiteLoginRequired,
        SiteLoginRejectedException => ErrorCode.SiteLoginRejected,
        SiteLayoutException => ErrorCode.SiteLayoutChanged,
        HttpRequestException or QBittorrentUnreachableException or QBittorrentRejectedException => ErrorCode.ServiceUnavailable,
        TaskCanceledException when !context.RequestAborted.IsCancellationRequested => ErrorCode.ServiceUnavailable,
        _ => null,
    };

    private static HttpStatusCode StatusOf(ErrorCode code) => code switch
    {
        ErrorCode.InvalidInput => HttpStatusCode.BadRequest,
        ErrorCode.MovieNotFound or ErrorCode.SeriesNotFound or ErrorCode.RequestNotFound or ErrorCode.ReportNotFound => HttpStatusCode.NotFound,
        ErrorCode.WrongStatus or ErrorCode.SiteCredentialsMissing or ErrorCode.DiscordWebhookMissing
            or ErrorCode.LibraryFileUntouchable or ErrorCode.LibraryChanged => HttpStatusCode.Conflict,
        ErrorCode.SiteLoginRejected => HttpStatusCode.UnprocessableEntity,
        _ => HttpStatusCode.ServiceUnavailable,
    };
}
