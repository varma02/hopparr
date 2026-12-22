using Hopparr.Server.Alerts;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Library;

/// <summary>Checks the mounts, and alerts once when they do not work.</summary>
public sealed class LibraryMonitor(AppConfig config, StatusStore statuses, AlertText alertText, ILogger<LibraryMonitor> logger)
{
    public LibraryCheck Check()
    {
        var check = LibraryCheck.Run(config.DownloadsPath, config.LibraryPath);
        statuses.Set("library", check.Status, check.Detail is null ? null : alertText.LibraryBroken(check.Detail));
        if (check.Detail is not null)
            logger.LogError("Downloads cannot be linked into the library: {Status}: {Detail}", check.Status, check.Detail);
        return check;
    }
}
