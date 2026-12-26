// The pages of the movies and series in the stand-in, which stub.cs includes: what they are, their files, and how these are deleted.
// Every video has a subtitle, and every folder a picture. GET /stub/media/calls tells what was deleted.
using System.Collections.Concurrent;
using Hopparr.Contracts;

static class StubMedia
{
    private static readonly HashSet<string> gone = [];
    private static readonly ConcurrentQueue<DeleteMediaFiles> calls = new();

    /// <summary>What was tried once. The first time, something has changed.</summary>
    private static readonly HashSet<string> tried = [];

    /// <param name="Torrent">That the file belongs to. Null when it is not from one.</param>
    private sealed record Entry(MediaFile File, string? Torrent);

    /// <param name="Title">Decides how the deletion goes.</param>
    private sealed record Media(MediaPage Page, string Title, List<Entry> Files, List<Entry> Others);

    public static void MapMovies(
        WebApplication app, RouteGroupBuilder admin, Func<List<LibraryMovieView>> library, Action<List<LibraryMovieView>> save, Func<int, string, MediaInfo?> infoOf)
    {
        app.MapGet("/stub/media/calls", () => calls);
        Map(admin.MapGroup("/media/movies"), ErrorCode.MovieNotFound,
            (id, itemId, lang) =>
            {
                var item = library().Find(m => id is null ? m.ItemId == itemId : m.TmdbId == id);
                if ((id is { } known ? infoOf(known, lang) : item is null ? null : new MediaInfo(item.TmdbId, item.ImdbId, item.Title, null, item.Year, null, null, [], null)) is not { } info) return null;
                return Create(info, item?.ItemId, item is null ? [] : FilesOf(item), library().Where(m => m != item).SelectMany(FilesOf));
            },
            deleted => save([.. library().Select(m => m with { Versions = [.. m.Versions.Where(v => !deleted.Contains(v.Path))] }).Where(m => m.Versions.Count > 0)]));

        static IEnumerable<Entry> FilesOf(LibraryMovieView movie) => WithOthers(movie.Versions.Select(v => new Entry(
            new MediaFile(v.Path, v.Kind, v.SizeBytes, null, v, [], null),
            v.Kind != LibraryFileKind.Link ? null : movie.Title.StartsWith("Double Feature") ? "Double.Feature.Collection.1080p-EXAMPLE" : $"{movie.Title.Replace(' ', '.')}.1080p-EXAMPLE")));
    }

    public static void MapSeries(RouteGroupBuilder admin, Func<List<StubLibrarySeries>> library, Action<List<StubLibrarySeries>> save) =>
        Map(admin.MapGroup("/media/series"), ErrorCode.SeriesNotFound,
            (id, itemId, lang) =>
            {
                var item = library().Find(s => id is null ? s.ItemId == itemId : s.TvdbId == id);
                var show = StubSeries.Find(id ?? 0);
                if (item is null && show is null) return null;
                var info = show is null
                    ? new MediaInfo(item!.TvdbId, item.ImdbId, item.Title, null, item.Year, null, null, [], null)
                    : new MediaInfo(id, show.ImdbId, lang == "hu" ? show.Title : show.OriginalTitle, show.OriginalTitle, show.Year, show.Overview, 45, ["Drama", "Science Fiction"], show.PosterUrl);
                return Create(info, item?.ItemId, item is null ? [] : FilesOf(item), []);
            },
            deleted =>
            {
                save([.. library().Select(s => s with { Episodes = [.. s.Episodes.Where(e => !deleted.Contains(e.File.Path))] })]);
                foreach (var series in library())
                    foreach (var season in StubSeries.Find(series.TvdbId ?? 0)?.Seasons ?? [])
                        season.InLibrary = series.Episodes.Count(e => e.Season == season.Number);
            });

    private static IEnumerable<Entry> FilesOf(StubLibrarySeries series) => WithOthers(series.Episodes.Select(e => new Entry(
        new MediaFile(e.File.Path, e.File.Kind, e.File.SizeBytes, e.Season, e.File, e.Numbers, e.Title), e.Torrent)));

    private static List<Entry> WithOthers(IEnumerable<Entry> videos)
    {
        var all = videos.SelectMany(v => (Entry[])
            [v, new(new MediaFile(v.File.Path.Replace(".mkv", ".hu.srt"), LibraryFileKind.Link, 61_000, v.File.Season, null, [], null), v.Torrent)]).ToList();
        if (all.Count > 0) all.Add(new Entry(new MediaFile($"{FolderOf(all[0].File.Path)}/poster.jpg", LibraryFileKind.RealFile, 412_000, null, null, [], null), null));
        return all.Where(e => !gone.Contains(e.File.Path)).ToList();
    }

    private static string FolderOf(string path) => string.Join('/', path.Split('/').Take(4));

    private static Media Create(MediaInfo info, Guid? itemId, IEnumerable<Entry> files, IEnumerable<Entry> others)
    {
        var entries = files.ToList();
        return new Media(
            new MediaPage(info, itemId is { } id ? [id] : [], [.. entries.Select(e => FolderOf(e.File.Path)).Distinct().Select(f => new MediaFolder(f, null))], [.. entries.Select(e => e.File)]),
            info.OriginalTitle ?? info.Title, entries, [.. others]);
    }

    private static void Map(RouteGroupBuilder media, ErrorCode notFound, Func<int?, Guid?, string, Media?> find, Action<IReadOnlyList<string>> delete)
    {
        media.MapGet("", (int? id, Guid? itemId, string lang) => find(id, itemId, lang) is { } found ? Results.Ok(found.Page) : Error(404, notFound));
        media.MapPost("/deletion-preview", (MediaFiles body) => Results.Ok(Preview(find(body.Media.Id, body.Media.ItemId, "en")!, body.Paths)));
        media.MapPost("/deletion", (DeleteMediaFiles body) =>
        {
            calls.Enqueue(body);
            var found = find(body.Media.Id, body.Media.ItemId, "en")!;
            if (found.Title.StartsWith("Changing") && tried.Add(found.Title)) return Error(409, ErrorCode.LibraryChanged);
            if (found.Title.StartsWith("Locked")) return Error(503, ErrorCode.LibraryNotWritable);
            var preview = Preview(found, body.Paths);
            var withTorrents = body.Torrents.Count > 0;
            if (!body.Files.SequenceEqual(preview.Files) || withTorrents && (!body.Torrents.SequenceEqual(preview.Torrents.Select(t => t.Hash)) || !body.OtherLinks.SequenceEqual(preview.OtherLinks)))
                return Error(409, ErrorCode.LibraryChanged);
            var deleted = withTorrents ? [.. preview.Files, .. preview.OtherLinks] : preview.Files;
            gone.UnionWith(deleted);
            delete(deleted);
            return Results.Ok(new DeletionResult(deleted, body.Paths is null ? [] : [.. found.Files.Select(e => e.File.Path).Except(deleted).Take(1)]));
        });
    }

    private static MediaDeletionPreview Preview(Media media, IReadOnlyList<string>? paths)
    {
        var chosen = media.Files.Where(e => e.File.Kind is LibraryFileKind.Link or LibraryFileKind.BrokenLink or LibraryFileKind.RealFile
            && (paths is null || paths.Contains(e.File.Path) || paths.Contains(e.File.Path.Replace(".hu.srt", ".mkv")))).ToList();
        var torrents = chosen.Where(e => e.File.Video is not null).Select(e => e.Torrent).OfType<string>().Distinct().ToList();
        return new MediaDeletionPreview(
            [.. chosen.Select(e => e.File.Path), .. tried.Contains(media.Title) ? ["/media/new-since-then.srt"] : (string[])[]],
            [.. chosen.Where(e => e.File is { Kind: LibraryFileKind.RealFile, Video: not null }).Select(e => e.File.Path)],
            [.. torrents.Select(name => new LibraryTorrent($"hash-of-{name}", name, name.Contains("COMPLETE") || name.Contains("Collection") ? 187_000 : 0))],
            [.. media.Files.Concat(media.Others).Except(chosen).Where(e => e.File.Video is not null && e.Torrent is { } torrent && torrents.Contains(torrent)).Select(e => e.File.Path)]);
    }

    private static IResult Error(int status, ErrorCode code) => Results.Json(new ApiError(code), statusCode: status);
}
