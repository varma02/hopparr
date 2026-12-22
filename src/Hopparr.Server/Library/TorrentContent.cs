using System.Text.RegularExpressions;

namespace Hopparr.Server.Library;

/// <summary>The files of a finished movie torrent that belong in the library.</summary>
public sealed partial record TorrentContent(string Video, IReadOnlyList<Subtitle> Subtitles)
{
    /// <summary>Smaller videos are samples, whatever they are called.</summary>
    private const long MinVideoBytes = 50_000_000;

    private static readonly HashSet<string> VideoExtensions =
        [".mkv", ".mp4", ".m4v", ".avi", ".ts", ".m2ts", ".mov", ".wmv", ".mpg", ".webm"];

    /// <param name="path">The torrent's single file, or its folder.</param>
    public static TorrentContent Read(string path)
    {
        var files = FindFiles(path);

        if (files.Any(f => DiscFolder().IsMatch(f.RelativePath)))
            throw new ImportException(ImportFailure.DiscFolder, $"'{path}' is a DVD or Blu-ray folder");

        var wanted = files.Where(f => !IsExtra(f.RelativePath)).ToList();
        var videos = wanted
            .Where(f => IsVideo(f.RelativePath) && f.Size >= MinVideoBytes)
            .OrderByDescending(f => f.Size)
            .ToList();
        var videoSize = videos.Count > 0 ? videos[0].Size : 0;

        // Compared by size, because packed releases can carry a plain sample and plain releases can carry packed subtitles.
        if (files.Where(f => RarVolume().IsMatch(f.RelativePath)).Sum(f => f.Size) > videoSize)
            throw new ImportException(ImportFailure.RarArchive, $"'{path}' is packed in RAR files");
        if (files.Where(f => DiscImage().IsMatch(f.RelativePath)).Sum(f => f.Size) > videoSize)
            throw new ImportException(ImportFailure.DiscImage, $"'{path}' is a disc image");
        if (videos.Count == 0)
            throw new ImportException(ImportFailure.NoVideo, $"'{path}' has no video file of a supported type");
        if (videos.Count > 1 && videos[1].Size > videoSize / 2)
            throw new ImportException(ImportFailure.SeveralVideos, $"'{path}' has several full-size videos, such as '{videos[0].RelativePath}' and '{videos[1].RelativePath}'");

        return new TorrentContent(videos[0].FullPath, Subtitle.Find(wanted.Select(f => f.FullPath), videos[0].FullPath));
    }

    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Whether a video or subtitle is a sample, trailer or bonus, judged by its file and folder names.</summary>
    public static bool IsExtra(string relativePath) =>
        ExtraFolder().IsMatch(relativePath) || ExtraFile().IsMatch(Path.GetFileNameWithoutExtension(relativePath));

    private static List<ContentFile> FindFiles(string path)
    {
        if (File.Exists(path))
            return [new ContentFile(path, Path.GetFileName(path), new FileInfo(path).Length)];
        if (!Directory.Exists(path))
            throw new ImportException(ImportFailure.ContentMissing, $"'{path}' does not exist for Hopparr. Check that the downloads folder is mounted at the same path as in qBittorrent.");

        // A torrent can contain symbolic links, which could point anywhere.
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false,
        };
        return new DirectoryInfo(path).EnumerateFiles("*", options)
            .Select(f => new ContentFile(f.FullName, Path.GetRelativePath(path, f.FullName), f.Length))
            .ToList();
    }

    private sealed record ContentFile(string FullPath, string RelativePath, long Size);

    [GeneratedRegex(@"(^|/)(BDMV|VIDEO_TS)/|\.ifo$", RegexOptions.IgnoreCase)]
    private static partial Regex DiscFolder();

    [GeneratedRegex(@"\.(rar|r\d\d)$", RegexOptions.IgnoreCase)]
    private static partial Regex RarVolume();

    [GeneratedRegex(@"\.(iso|img|nrg)$", RegexOptions.IgnoreCase)]
    private static partial Regex DiscImage();

    [GeneratedRegex(@"(^|/)(samples?|minta(vide\w+)?|extras?|bonus|featurettes?|trailers?|behind the scenes|deleted scenes|interviews?)/", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraFolder();

    [GeneratedRegex(@"^(sample|minta(vide\w+)?)([-._ ]|$)|[-._ ](sample|minta(vide\w+)?|trailer)$|-(featurette|behindthescenes|deleted(scene)?|interview)$", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraFile();
}
