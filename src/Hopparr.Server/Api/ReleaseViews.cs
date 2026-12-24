using Hopparr.Server.Releases;
using Hopparr.Server.Requests;
using Hopparr.Server.Shows;
using Hopparr.Server.Sites;

namespace Hopparr.Server.Api;

/// <summary>Shows what an admin's own search has found.</summary>
public static class ReleaseViews
{
    public static MovieReleaseView Show(FoundRelease found, ITorrentSite site) => new(Show(found.Candidate, found.IsDownloading, site), found.Copy);

    public static SeriesReleaseView Show(FoundSeriesRelease found, ITorrentSite site)
    {
        var (candidate, inLibrary, isDownloading) = found;
        return new SeriesReleaseView(
            Show(candidate.Release, isDownloading, site),
            candidate.Coverage?.FirstSeason,
            candidate.Coverage?.LastSeason,
            candidate.Coverage?.Episodes ?? [],
            candidate.BytesPerEpisode,
            inLibrary);
    }

    private static ReleaseView Show(Candidate candidate, bool isDownloading, ITorrentSite site) => new(
        candidate.Torrent.Id,
        candidate.Torrent.Name,
        candidate.Quality,
        candidate.AudioLanguages,
        candidate.SubtitleLanguages,
        candidate.Torrent.SizeBytes,
        candidate.Torrent.Seeders,
        candidate.Rejections,
        site.DetailsUrl(candidate.Torrent.Id),
        candidate.Torrent.UploadedAt,
        candidate.IsAudioGuessed,
        isDownloading);
}
