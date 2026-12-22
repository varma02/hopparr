using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>The body of every error the UI has to explain, except a <see cref="RequestRefusal"/>.</summary>
public sealed record ApiError(ErrorCode Code);

[JsonConverter(typeof(JsonStringEnumConverter<ErrorCode>))]
public enum ErrorCode
{
    InvalidInput,
    MovieNotFound,
    RequestNotFound,

    /// <summary>The request's current status does not allow this action.</summary>
    WrongStatus,
    SiteLoginRequired,

    /// <summary>A login needs the user name and password to be set first.</summary>
    SiteCredentialsMissing,

    /// <summary>Wrong user name, password or 2FA code.</summary>
    SiteLoginRejected,
    SiteLayoutChanged,

    DiscordWebhookMissing,

    /// <summary>TMDB, Jellyfin, qBittorrent, the site or Discord did not answer properly.</summary>
    ServiceUnavailable,
}
