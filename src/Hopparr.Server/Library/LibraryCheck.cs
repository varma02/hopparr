namespace Hopparr.Server.Library;

public enum LibraryCheckStatus { Ok, Missing, DownloadsNotReadable, CannotLink }

/// <param name="Detail">What went wrong, for the admin. Null when all is well.</param>
public sealed record LibraryCheck(LibraryCheckStatus Status, string? Detail)
{
    /// <summary>Tries a real symlink from the library to the downloads folder and removes it again.</summary>
    public static LibraryCheck Run(string downloadsFolder, string libraryFolder)
    {
        foreach (var folder in new[] { downloadsFolder, libraryFolder })
        {
            if (!Directory.Exists(folder))
                return new(LibraryCheckStatus.Missing, $"'{folder}' does not exist");
        }

        try
        {
            Directory.EnumerateFileSystemEntries(downloadsFolder).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(LibraryCheckStatus.DownloadsNotReadable, e.Message);
        }

        var probe = Path.Combine(libraryFolder, $".hopparr-probe-{Guid.NewGuid():N}");
        try
        {
            File.CreateSymbolicLink(probe, downloadsFolder);
            try
            {
                Directory.EnumerateFileSystemEntries(probe).Any();
            }
            finally
            {
                File.Delete(probe);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(LibraryCheckStatus.CannotLink, e.Message);
        }
        return new(LibraryCheckStatus.Ok, null);
    }
}
