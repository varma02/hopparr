using Hopparr.Server.Alerts;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Library;

/// <summary>Checks the mounts, and alerts once for each library where they do not work.</summary>
public sealed class LibraryMonitor(AppConfig config, StatusStore statuses, AlertText alertText, ILogger<LibraryMonitor> logger)
{
    public LibraryCheck CheckMovies() => Check("library", config.LibraryPath);

    public LibraryCheck CheckSeries() => Check("series library", config.SeriesPath);

    /// <param name="subject">Its name in the <see cref="StatusStore"/>.</param>
    private LibraryCheck Check(string subject, string folder)
    {
        var check = LibraryCheck.Run(config.DownloadsPath, folder);
        statuses.Set(subject, check.Status, check.Detail is null ? null : alertText.LibraryBroken(folder, check.Detail));
        if (check.Detail is not null)
            logger.LogError("Downloads cannot be linked into {Folder}: {Status}: {Detail}", folder, check.Status, check.Detail);
        return check;
    }
}
