using System.Text.RegularExpressions;
using Hopparr.Server.Downloads;

namespace Hopparr.Server.Library;

/// <summary>The files of a movie torrent that belong in the library.</summary>
/// <param name="Subtitles">Only those that are downloaded completely.</param>
public sealed partial record TorrentContent(TorrentFile Video, IReadOnlyList<Subtitle> Subtitles)
{
    /// <summary>Smaller videos are samples, whatever they are called.</summary>
    private const long MinVideoBytes = 50_000_000;

    private static readonly HashSet<string> VideoExtensions =
        [".mkv", ".mp4", ".m4v", ".avi", ".ts", ".m2ts", ".mov", ".wmv", ".mpg", ".webm"];

    /// <param name="chosen">The name of the video that an admin picked; null to find the movie.</param>
    /// <exception cref="ImportException"/>
    public static TorrentContent Read(IReadOnlyList<TorrentFile> files, string? chosen)
    {
        var wanted = files.Where(f => !IsExtra(f.Name)).ToList();
        var videos = wanted
            .Where(f => IsVideo(f.Name) && f.SizeBytes >= MinVideoBytes)
            .OrderByDescending(f => f.SizeBytes)
            .ToList();
        if (chosen is null)
        {
            RefuseUnsupported(files, videos);
            return new TorrentContent(videos[0], FindSubtitles(wanted, videos[0]));
        }

        var video = files.FirstOrDefault(f => f.Name == chosen)
            ?? throw new ImportException(ImportFailure.NoVideo, $"the torrent has no '{chosen}'");
        var others = videos.Where(v => v != video).ToList();
        return new TorrentContent(video, FindSubtitles(wanted.Where(f => BelongsTo(f.Name, video.Name, others)), video));
    }

    /// <summary>Everything that an admin can pick, largest first.</summary>
    public static IEnumerable<TorrentFile> VideosIn(IReadOnlyList<TorrentFile> files) =>
        files.Where(f => IsVideo(f.Name)).OrderByDescending(f => f.SizeBytes);

    private static void RefuseUnsupported(IReadOnlyList<TorrentFile> files, List<TorrentFile> videos)
    {
        var videoSize = videos.Count > 0 ? videos[0].SizeBytes : 0;
        RefusePacked(files, videoSize);
        if (videos.Count == 0)
            throw new ImportException(ImportFailure.NoVideo, "the torrent has no video file of a supported type");
        if (videos.Count > 1 && videos[1].SizeBytes > videoSize / 2)
            throw new ImportException(ImportFailure.SeveralVideos, $"the torrent has several full-size videos, such as '{videos[0].Name}' and '{videos[1].Name}'");
    }

    /// <summary>
    /// Refuses discs and archives. They are compared by size with the plain videos, because packed releases can carry a plain
    /// sample and plain releases can carry packed subtitles.
    /// </summary>
    /// <exception cref="ImportException"/>
    public static void RefusePacked(IReadOnlyList<TorrentFile> files, long videoSize)
    {
        if (files.Any(f => DiscFolder().IsMatch(f.Name)))
            throw new ImportException(ImportFailure.DiscFolder, "the torrent is a DVD or Blu-ray folder");
        if (files.Where(f => RarVolume().IsMatch(f.Name)).Sum(f => f.SizeBytes) > videoSize)
            throw new ImportException(ImportFailure.RarArchive, "the torrent is packed in RAR files");
        if (files.Where(f => DiscImage().IsMatch(f.Name)).Sum(f => f.SizeBytes) > videoSize)
            throw new ImportException(ImportFailure.DiscImage, "the torrent is a disc image");
    }

    /// <summary>In a pack of movies, a subtitle is the video's when it is named after it, or nearer to it than to any other video.</summary>
    public static bool BelongsTo(string subtitle, string video, IEnumerable<TorrentFile> otherVideos)
    {
        if (subtitle.StartsWith(Path.ChangeExtension(video, null) + ".", StringComparison.OrdinalIgnoreCase)) return true;
        var folder = Path.GetDirectoryName(subtitle)!;
        while (folder != "" && !video.StartsWith(folder + "/", StringComparison.Ordinal))
            folder = Path.GetDirectoryName(folder)!;
        return !otherVideos.Any(v => folder == "" || v.Name.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    /// <summary>Incomplete ones are left out only after all have their names, so that these do not change once they are complete.</summary>
    public static IReadOnlyList<Subtitle> FindSubtitles(IEnumerable<TorrentFile> files, TorrentFile video)
    {
        var filesByPath = files.ToDictionary(f => f.Path);
        return Subtitle.Find(filesByPath.Keys, video.Path).Where(s => filesByPath[s.Path].Progress >= 1).ToList();
    }

    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Whether a video or subtitle is a sample, trailer or bonus, judged by its file and folder names.</summary>
    public static bool IsExtra(string relativePath) =>
        ExtraFolder().IsMatch(relativePath) || ExtraFile().IsMatch(Path.GetFileNameWithoutExtension(relativePath));

    public static bool IsSample(string relativePath) => IsExtra(relativePath) && SampleWord().IsMatch(relativePath);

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

    [GeneratedRegex(@"(?<![a-z])(samples?|minta(vide\w+)?)(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex SampleWord();
}
