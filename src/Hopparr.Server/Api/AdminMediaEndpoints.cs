using Hopparr.Server.Library;
using Hopparr.Server.Movies;

namespace Hopparr.Server.Api;

/// <summary>The pages of the movies and series in the panel. The contracts describe them.</summary>
public static class AdminMediaEndpoints
{
    public static void MapAdminMediaEndpoints(this RouteGroupBuilder admin)
    {
        var movies = admin.MapGroup("/media/movies");
        movies.MapGet("", (int? id, Guid? itemId, Language lang, MediaService media, CancellationToken ct) => media.GetMovieAsync(Key(id, itemId), lang, ct));
        movies.MapPost("/deletion-preview", (MediaFiles body, MediaService media, CancellationToken ct) => media.PreviewMovieDeletionAsync(body, ct));
        movies.MapPost("/deletion", (DeleteMediaFiles body, MediaService media, CancellationToken ct) => media.DeleteMovieAsync(body, ct));

        var series = admin.MapGroup("/media/series");
        series.MapGet("", (int? id, Guid? itemId, Language lang, MediaService media, CancellationToken ct) => media.GetSeriesAsync(Key(id, itemId), lang, ct));
        series.MapPost("/deletion-preview", (MediaFiles body, MediaService media, CancellationToken ct) => media.PreviewSeriesDeletionAsync(body, ct));
        series.MapPost("/deletion", (DeleteMediaFiles body, MediaService media, CancellationToken ct) => media.DeleteSeriesAsync(body, ct));
    }

    private static MediaKey Key(int? id, Guid? itemId) => id is null && itemId is null ? throw new ApiException(ErrorCode.InvalidInput) : new MediaKey(id, itemId);
}
