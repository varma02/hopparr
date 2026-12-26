using Hopparr.Server.Downloads;
using Hopparr.Server.Shows;

namespace Hopparr.Server.Library;

/// <summary>An episode in a torrent, or two of them in one file.</summary>
/// <param name="Subtitles">Only those that are downloaded completely.</param>
public sealed record EpisodeVideo(TorrentFile Video, int Season, IReadOnlyList<int> Episodes, IReadOnlyList<Subtitle> Subtitles);

/// <summary>
/// The files of a series torrent. A file belongs to the episodes that its name tells; the season can also come from a folder or
/// from the torrent's name. Specials, samples and extras are left out.
/// </summary>
public static class EpisodeContent
{
    /// <summary>All episodes of the torrent, whether or not they are wanted and downloaded, by season and number.</summary>
    /// <param name="order">In which the names number the episodes; null for the default one. What it lacks is left out.</param>
    /// <exception cref="ImportException">Its files cannot be used, or none of them is known to be an episode.</exception>
    public static IReadOnlyList<EpisodeVideo> Read(IReadOnlyList<TorrentFile> files, string torrentName, EpisodeOrder? order = null) =>
        ReadNamed(files, torrentName)
            .Select(e => Translate(e, order))
            .OfType<EpisodeVideo>()
            .OrderBy(e => e.Season).ThenBy(e => e.Episodes[0])
            .ToList();

    private static EpisodeVideo? Translate(EpisodeVideo named, EpisodeOrder? order) => order is null ? named
        : order.Translate(new EpisodeName(named.Season, named.Episodes)) is { Season: { } season } name ? named with { Season = season, Episodes = name.Episodes }
        : null;

    /// <summary>With the numbers that the names have.</summary>
    private static List<EpisodeVideo> ReadNamed(IReadOnlyList<TorrentFile> files, string torrentName)
    {
        var videos = files.Where(f => TorrentContent.IsVideo(f.Name) && !TorrentContent.IsExtra(f.Name)).ToList();
        TorrentContent.RefusePacked(files, videos.Sum(v => v.SizeBytes));

        var episodes = videos
            .Select(video => (Video: video, Name: NameOf(video, videos, torrentName)))
            .Where(v => v.Name is { Season: > 0, Episodes: [> 0, ..] })
            // Of two files with the same episode, the smaller one is a sample.
            .OrderByDescending(v => v.Video.SizeBytes)
            .DistinctBy(v => (v.Name.Season, v.Name.Episodes[0]))
            .Select(v => new EpisodeVideo(v.Video, v.Name.Season!.Value, v.Name.Episodes, []))
            .ToList();
        if (episodes.Count == 0)
            throw new ImportException(ImportFailure.NoVideo, "the torrent has no video whose name tells its season and episode");
        return episodes.ConvertAll(e => e with { Subtitles = TorrentContent.FindSubtitles(SubtitlesOf(e, files, torrentName, videos), e.Video) });
    }

    /// <summary>The videos that an admin assigned to episodes, whatever their names say.</summary>
    /// <exception cref="ImportException">The torrent does not have one of them.</exception>
    public static IReadOnlyList<EpisodeVideo> ReadChosen(IReadOnlyList<TorrentFile> files, int season, IReadOnlyList<EpisodeFileChoice> choices)
    {
        var videos = TorrentContent.VideosIn(files).ToList();
        return choices.GroupBy(c => c.Path).Select(choice =>
        {
            var video = videos.Find(v => v.Name == choice.Key)
                ?? throw new ImportException(ImportFailure.NoVideo, $"the torrent has no '{choice.Key}'");
            var others = videos.Where(v => v != video);
            var subtitles = files.Where(f => !TorrentContent.IsExtra(f.Name) && TorrentContent.BelongsTo(f.Name, video.Name, others));
            return new EpisodeVideo(video, season, choice.Select(c => c.Episode).Order().ToList(), TorrentContent.FindSubtitles(subtitles, video));
        }).ToList();
    }

    /// <summary>
    /// The names of the files to download for some episodes: their videos and subtitles, and the NFO files and samples that are
    /// not about something else. Empty when the torrent has none of the episodes.
    /// </summary>
    /// <param name="order">As for <see cref="Read"/>.</param>
    /// <exception cref="ImportException">As <see cref="Read"/>.</exception>
    public static IReadOnlySet<string> WantedFiles(
        IReadOnlyList<TorrentFile> files, string torrentName, Func<EpisodeVideo, bool> isWanted, EpisodeOrder? order = null)
    {
        var episodes = ReadNamed(files, torrentName);
        var videos = episodes.Select(e => e.Video).ToList();
        var wanted = episodes.Where(e => Translate(e, order) is { } episode && isWanted(episode)).ToList();
        if (wanted.Count == 0) return new HashSet<string>();
        return wanted
            .SelectMany(e => SubtitlesOf(e, files, torrentName, videos).Prepend(e.Video))
            .Concat(files.Except(videos).Where(f => IsInfoOrSample(f.Name) && wanted.Any(e => IsAbout(NearestName(f, torrentName), e))))
            .Select(f => f.Name)
            .ToHashSet();
    }

    /// <summary>All videos, samples and extras included, with what the names say about them, for an admin to assign.</summary>
    /// <param name="order">As for <see cref="Read"/>.</param>
    public static IReadOnlyList<DownloadedEpisode> ListVideos(IReadOnlyList<TorrentFile> files, string torrentName, EpisodeOrder? order = null)
    {
        var videos = TorrentContent.VideosIn(files).ToList();
        return videos.ConvertAll(v =>
        {
            var name = NameOf(v, videos, torrentName);
            if (order is not null) name = order.Translate(name) ?? new EpisodeName(null, []);
            return new DownloadedEpisode(v.Name, v.SizeBytes, name.Season, name.Episodes is [var first, ..] ? first : null);
        });
    }

    private static EpisodeName NameOf(TorrentFile video, IReadOnlyList<TorrentFile> videos, string torrentName)
    {
        var names = NamesOf(video, torrentName).ToList();
        // The name of a folder or torrent is about this video alone only when there is no other one in it.
        var episodes = EpisodeName.Parse(names[0].Name);
        if (episodes.Episodes.Count == 0)
        {
            episodes = names.Skip(1)
                .Where(n => videos.All(v => v == video || !v.Name.StartsWith(n.Folder, StringComparison.Ordinal)))
                .Select(n => EpisodeName.Parse(n.Name))
                .FirstOrDefault(n => n.Episodes.Count > 0, episodes);
        }
        return episodes with { Season = episodes.Season ?? names.Select(n => EpisodeName.Parse(n.Name).Season).FirstOrDefault(s => s is not null) };
    }

    private static IEnumerable<TorrentFile> SubtitlesOf(
        EpisodeVideo episode, IReadOnlyList<TorrentFile> files, string torrentName, IReadOnlyList<TorrentFile> videos)
    {
        var others = videos.Where(v => v != episode.Video).ToList();
        return files
            .Where(f => Subtitle.IsSubtitle(f.Name) && !TorrentContent.IsExtra(f.Name))
            .Where(f => NearestName(f, torrentName) is { Episodes.Count: > 0 } name
                ? IsAbout(name, episode)
                : TorrentContent.BelongsTo(f.Name, episode.Video.Name, others));
    }

    /// <summary>What the file's name says, and where it says nothing, what the names of its folders and the torrent say.</summary>
    private static EpisodeName NearestName(TorrentFile file, string torrentName)
    {
        var names = NamesOf(file, torrentName).Select(n => EpisodeName.Parse(n.Name)).ToList();
        return new EpisodeName(
            names.Select(n => n.Season).FirstOrDefault(s => s is not null),
            names.Select(n => n.Episodes).FirstOrDefault(e => e.Count > 0, []));
    }

    /// <summary>The names of a file, its folders and the torrent, from the inside out, and in which folder of the torrent they apply.</summary>
    private static IEnumerable<(string Name, string Folder)> NamesOf(TorrentFile file, string torrentName)
    {
        yield return (Path.GetFileNameWithoutExtension(file.Name), file.Name);
        for (var folder = Path.GetDirectoryName(file.Name)!; folder != ""; folder = Path.GetDirectoryName(folder)!)
            yield return (Path.GetFileName(folder), folder + "/");
        yield return (torrentName, "");
    }

    private static bool IsAbout(EpisodeName name, EpisodeVideo episode) =>
        (name.Season ?? episode.Season) == episode.Season
        && (name.Episodes.Count == 0 || name.Episodes.Intersect(episode.Episodes).Any());

    private static bool IsInfoOrSample(string name) =>
        Path.GetExtension(name).Equals(".nfo", StringComparison.OrdinalIgnoreCase)
        || (TorrentContent.IsVideo(name) && TorrentContent.IsSample(name));
}
