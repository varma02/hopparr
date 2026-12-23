using System.Text.Json.Serialization;

namespace Hopparr.Contracts;

/// <summary>The body of every error the UI has to explain, except a <see cref="RequestRefusal"/>.</summary>
public sealed record ApiError(ErrorCode Code);

[JsonConverter(typeof(JsonStringEnumConverter<ErrorCode>))]
public enum ErrorCode
{
    InvalidInput,
    MovieNotFound,
    SeriesNotFound,
    RequestNotFound,
    ReportNotFound,

    /// <summary>The current status of the request or report does not allow this action.</summary>
    WrongStatus,
    SiteLoginRequired,

    /// <summary>A login needs the user name and password to be set first.</summary>
    SiteCredentialsMissing,

    /// <summary>Wrong user name, password or 2FA code.</summary>
    SiteLoginRejected,
    SiteLayoutChanged,

    DiscordWebhookMissing,

    /// <summary>The <see cref="LibraryFileKind"/> of this file does not allow it to be deleted.</summary>
    LibraryFileUntouchable,

    /// <summary>Nothing was deleted, because something is not as the preview said. Show a new preview.</summary>
    LibraryChanged,

    /// <summary>Some library files could not be deleted, most likely because of missing permissions. The movie is still listed.</summary>
    LibraryNotWritable,

    /// <summary>TMDB, Jellyfin, qBittorrent, the site or Discord did not answer properly.</summary>
    ServiceUnavailable,
}
