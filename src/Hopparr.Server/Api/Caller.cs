using System.Security.Cryptography;
using System.Text;

namespace Hopparr.Server.Api;

/// <summary>Who the plugin calls for. Trusted, because only the plugin knows the shared secret.</summary>
public sealed record Caller(Guid UserId, bool IsAdmin)
{
    /// <summary>Lets endpoints take the caller as a parameter.</summary>
    public static ValueTask<Caller?> BindAsync(HttpContext context) => ValueTask.FromResult(context.Features.Get<Caller>());

    /// <summary>Middleware for everything under /api.</summary>
    public static Func<HttpContext, RequestDelegate, Task> Authenticate(string secret)
    {
        var expected = Encoding.UTF8.GetBytes(secret);
        return (context, next) =>
        {
            var headers = context.Request.Headers;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(headers[HopparrHeaders.Secret].ToString()), expected)
                || !Guid.TryParse(headers[HopparrHeaders.UserId], out var userId))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }
            context.Features.Set(new Caller(userId, bool.TryParse(headers[HopparrHeaders.IsAdmin], out var isAdmin) && isAdmin));
            return next(context);
        };
    }
}
