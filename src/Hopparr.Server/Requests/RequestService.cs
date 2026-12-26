using Hopparr.Server.Api;
using Hopparr.Server.Downloads;
using Hopparr.Server.Jellyfin;
using Hopparr.Server.Library;
using Hopparr.Server.Movies;
using Hopparr.Server.Releases;
using Hopparr.Server.Sites;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Requests;

/// <param name="Copy">See <see cref="ReleaseView"/>, like <paramref name="IsDownloading"/>.</param>
public sealed record FoundRelease(Candidate Candidate, LibraryCopy? Copy, bool IsDownloading);

/// <summary>What users and admins can do with movies: search, request, pick a release, and what <see cref="RequestLifecycle{TRequest}"/> has.</summary>
/// <remarks>What cannot be done is thrown as <see cref="RequestRefusedException"/> or <see cref="ApiException"/>.</remarks>
public sealed class RequestService(
    TmdbClient tmdb,
    JellyfinClient jellyfin,
    MovieStore requests,
    SettingsStore settings,
    ReleaseSearch search,
    LibraryService library,
    QBittorrentClient qBittorrent,
    RequestWorkflow workflow,
    IHostApplicationLifetime lifetime,
    TimeProvider clock) : RequestLifecycle<MovieRequest>(requests, settings, jellyfin, qBittorrent, lifetime, clock)
{
    private readonly MovieStore requests = requests;

    protected override KindLimits LimitsIn(RequestLimits limits) => limits.Movies;

    protected override Task RunAsync(MovieRequest request, CancellationToken ct) => workflow.RunAsync(request.Id, ct);

    protected override Task StopAsync(MovieRequest request, bool deleteFiles, CancellationToken ct) => workflow.StopAsync(request.Id, deleteFiles, ct);

    /// <summary>Released movies that are not in the library.</summary>
    /// <param name="query">A title, or an IMDb ID or address, which finds a movie even if it is erotic.</param>
    public async Task<IReadOnlyList<(MovieHit Hit, Movie Movie)>> SearchMoviesAsync(string query, Language language, CancellationToken ct) =>
        (await FindMoviesAsync(query, language, ct))
            .Where(m => m.Details.IsReleased(Today) && !m.IsInLibrary && (!m.Details.IsErotic || ImdbId.In(query) is not null))
            .Select(m => (m.Hit, m.Details.Movie))
            .ToList();

    /// <summary>Of the movies trending this week, those in the library and those that can be requested.</summary>
    public async Task<IReadOnlyList<(MovieHit Hit, Movie Movie, bool IsInLibrary)>> GetTrendingAsync(Language language, CancellationToken ct) =>
        (await CompareWithLibraryAsync(AskTrendingAsync(language, ct), ct))
            .Where(m => (m.IsInLibrary || m.Details.IsReleased(Today)) && !m.Details.IsErotic)
            .Select(m => (m.Hit, m.Details.Movie, m.IsInLibrary))
            .ToList();

    /// <summary>All movies that TMDB finds by a title, or by an IMDb ID or address, for an admin.</summary>
    public Task<IReadOnlyList<(MovieHit Hit, MovieDetails Details, bool IsInLibrary)>> FindMoviesAsync(
        string query, Language language, CancellationToken ct) => CompareWithLibraryAsync(AskTmdbAsync(query, language, ct), ct);

    private async Task<IReadOnlyList<(MovieHit Hit, MovieDetails Details, bool IsInLibrary)>> CompareWithLibraryAsync(
        Task<IEnumerable<(MovieHit Hit, MovieDetails? Details)>> asking, CancellationToken ct)
    {
        var library = Jellyfin.GetLibraryAsync(ct);
        var found = await asking;
        var known = await library;
        return found
            .Where(pair => pair.Details is not null)
            .Select(pair => (pair.Hit, pair.Details!, known.Contains(pair.Details!.Movie)))
            .ToList();
    }

    private async Task<IEnumerable<(MovieHit Hit, MovieDetails? Details)>> AskTmdbAsync(string query, Language language, CancellationToken ct)
    {
        if (ImdbId.In(query) is { } imdbId)
        {
            var found = await tmdb.FindAsync(imdbId, ct) is { } tmdbId ? await tmdb.GetMovieAsync(tmdbId, ct) : null;
            return found is null ? [] : [(found.ShowIn(language), found)];
        }
        return await WithDetailsAsync(await tmdb.SearchAsync(query, language, ct), ct);
    }

    private async Task<IEnumerable<(MovieHit Hit, MovieDetails? Details)>> AskTrendingAsync(Language language, CancellationToken ct) =>
        await WithDetailsAsync(await tmdb.GetTrendingMoviesAsync(language, ct), ct);

    private async Task<IEnumerable<(MovieHit Hit, MovieDetails? Details)>> WithDetailsAsync(IReadOnlyList<MovieHit> hits, CancellationToken ct) =>
        hits.Zip(await Task.WhenAll(hits.Select(hit => tmdb.GetMovieAsync(hit.TmdbId, ct))));

    public async Task<MovieDetails> GetMovieAsync(int tmdbId, CancellationToken ct) =>
        await tmdb.GetMovieAsync(tmdbId, ct) ?? throw new ApiException(ErrorCode.MovieNotFound);

    /// <summary>For each of these movies the request that a new one would join, or the denied one that forbids a new one.</summary>
    public IReadOnlyList<MovieRequest> GetCurrent(IReadOnlySet<int> tmdbIds)
    {
        var (now, denialDays) = (Now, DenialDays);
        return requests.GetLatest()
            .Where(r => tmdbIds.Contains(r.Movie.TmdbId) && (r.IsActive || r.BlockAt(now, denialDays) is not null))
            .ToList();
    }

    /// <summary>Joins the movie's active request if there is one.</summary>
    public async Task<MovieRequest> CreateAsync(int tmdbId, Caller caller, CancellationToken ct)
    {
        var answerTime = AnswerTime(ct);
        var limit = LimitFor(caller);
        var details = await GetMovieAsync(tmdbId, ct);
        if (!details.IsReleased(Today)) throw new RequestRefusedException(RefusalReason.NotReleased);
        if ((await Jellyfin.GetLibraryAsync(ct)).Contains(details.Movie)) throw new RequestRefusedException(RefusalReason.AlreadyInLibrary);
        if (GetCurrent(new HashSet<int> { tmdbId }) is [{ IsActive: false }]) throw new RequestRefusedException(RefusalReason.Denied);

        var request = requests.CreateOrJoin(await NewRequestAsync(details.Movie, caller, ct), limit);
        return (await StartAsync([request], answerTime))[0];
    }

    /// <summary>The admin's own search. It also works for movies that are not released, not requested or in the library.</summary>
    /// <param name="text">Searched for instead of the movie; null for the movie.</param>
    public async Task<IReadOnlyList<FoundRelease>> SearchReleasesAsync(int tmdbId, string? text, CancellationToken ct)
    {
        var movie = (await GetMovieAsync(tmdbId, ct)).Movie;
        var versions = library.GetVersionsAsync(movie, ct);
        var ranking = await search.FindAllAsync(movie, text, ct);

        var all = requests.GetAll();
        var copyOf = CopyFinder(await versions, all);
        var downloading = all.Where(r => r.Movie.TmdbId == tmdbId && r.IsRunning).Select(r => r.TorrentId).ToHashSet();
        return ranking.Accepted.Concat(ranking.Rejected).Select(candidate =>
        {
            var isDownloading = downloading.Contains(candidate.Torrent.Id);
            return new FoundRelease(candidate, isDownloading ? null : copyOf(candidate.Torrent), isDownloading);
        }).ToList();
    }

    /// <summary>Tells which version of the library is from a release. A broken link does not count: downloading the same release again repairs it.</summary>
    private static Func<SiteTorrent, LibraryCopy?> CopyFinder(IReadOnlyList<(Guid ItemId, LibraryVersion Version)> versions, IReadOnlyList<MovieRequest> requests)
    {
        var copies = versions
            .Where(v => v.Version.Kind is LibraryFileKind.Link or LibraryFileKind.RealFile)
            .Select(v => (File: LibraryFolder.TargetOf(v.Version.Path) ?? v.Version.Path, Copy: new LibraryCopy(v.ItemId, v.Version.VersionId)))
            .ToList();
        var downloaded = requests.Where(r => r is { VideoPath: not null, ContentPath: not null }).ToLookup(r => r.TorrentId, r => r.ContentPath!);
        return torrent => copies.Find(c =>
            downloaded[torrent.Id].Any(path => c.File == path || c.File.StartsWith(path + "/")) || LibraryFolder.IsNamedAfter(c.File, torrent.Name)).Copy;
    }

    /// <summary>Downloads the best release that the profile allows for a movie that is in the library already.</summary>
    /// <param name="bad">The versions, by their paths in the library, that it is better than. No other one is removed, except broken links.</param>
    /// <param name="old">For the bad versions. Broken links go in any case.</param>
    /// <returns>Null when there is no such release, besides those that the library has. No request is left behind then.</returns>
    public async Task<MovieRequest?> DownloadBetterAsync(int tmdbId, IReadOnlyList<string> bad, OldVersions old, Requester admin, CancellationToken ct)
    {
        // Something is coming already, which an admin picked in the meantime.
        if (requests.GetActive().FirstOrDefault(r => r.Movie.TmdbId == tmdbId && r.IsRunning) is { } running) return running;

        var movie = (await GetMovieAsync(tmdbId, ct)).Movie;
        var versions = await library.GetVersionsAsync(movie, ct);
        var copyOf = CopyFinder(versions, requests.GetAll());
        var ranking = await search.FindBestAsync(movie, ct, isLeftOut: torrent => copyOf(torrent) is not null);
        if (ranking.Accepted.FirstOrDefault()?.Torrent is not { } best) return null;

        var replaced = versions.Select(v => v.Version)
            .Where(v => LibraryFiles.IsChangeable(v.Kind) && (v.Kind == LibraryFileKind.BrokenLink || (old != OldVersions.Keep && bad.Contains(v.Path))))
            .Select(v => v.Path)
            .ToList();
        var torrents = old == OldVersions.DeleteTorrents ? await library.FindTorrentsAsync(replaced, ct) : [];
        var now = Now;
        var request = new MovieRequest(Guid.NewGuid(), movie, [admin], now, RequestStatus.Searching, now).Download(best.Id, best.Name, now) with
        {
            Replaces = replaced.Count > 0 ? new ReplacedVersions(replaced, torrents) { Contents = replaced.Select(LibraryFolder.ContentOf).ToList() } : null,
        };
        request = requests.Assign(request, isInLibrary: true);
        await workflow.RunAsync(request.Id, ct);
        return request;
    }

    /// <summary>Downloads a release that the admin picked, whether or not the profile accepts it.</summary>
    public Task<MovieRequest> DownloadAsync(int tmdbId, DownloadRelease release, Caller admin, CancellationToken ct) =>
        AssignAsync(tmdbId, request => request.Download(release.TorrentId, release.Name, Now), admin, ct);

    /// <summary>The videos of any torrent in qBittorrent, largest first.</summary>
    public async Task<IEnumerable<TorrentFile>> GetVideosAsync(string hash, CancellationToken ct) =>
        TorrentContent.VideosIn(await QBittorrent.GetFilesAsync(await GetTorrentAsync(hash, ct), ct));

    /// <summary>Brings a file into the library as this movie, once its torrent is complete.</summary>
    public async Task<MovieRequest> ImportAsync(int tmdbId, ImportVideo video, Caller admin, CancellationToken ct)
    {
        var torrent = await GetTorrentAsync(video.Hash, ct);
        if (TorrentContent.VideosIn(await QBittorrent.GetFilesAsync(torrent, ct)).All(f => f.Name != video.Path))
            throw new ApiException(ErrorCode.InvalidInput);

        var download = requests.GetActive().FirstOrDefault(r =>
            r.Movie.TmdbId == tmdbId && r.Status == RequestStatus.Downloading && r.TorrentHash == torrent.Hash);
        if (download is null)
            return await AssignAsync(tmdbId, request => request.Import(torrent, video.Path, Now), admin, ct);

        await workflow.ChooseFileAsync(download.Id, torrent, video.Path, Stopping);
        return await StartAsync(download, ct);
    }

    /// <param name="pick">Gives a new request its download. They are saved together, so that no search can start for it.</param>
    private async Task<MovieRequest> AssignAsync(int tmdbId, Func<MovieRequest, MovieRequest> pick, Caller admin, CancellationToken ct)
    {
        var movie = (await GetMovieAsync(tmdbId, ct)).Movie;
        var isInLibrary = (await Jellyfin.GetLibraryAsync(ct)).Contains(movie);
        var request = requests.Assign(pick(await NewRequestAsync(movie, admin, ct)), isInLibrary);
        return await StartAsync(request, ct);
    }

    private DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private async Task<MovieRequest> NewRequestAsync(Movie movie, Caller caller, CancellationToken ct)
    {
        var requester = await RequesterAsync(caller, ct);
        var now = Now;
        return new MovieRequest(Guid.NewGuid(), movie, [requester], now, RequestStatus.Searching, now);
    }
}
