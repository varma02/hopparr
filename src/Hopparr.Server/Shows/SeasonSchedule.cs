namespace Hopparr.Server.Shows;

/// <summary>When the request of a season has something to do next.</summary>
public static class SeasonSchedule
{
    public static readonly TimeSpan DownloadCheckInterval = TimeSpan.FromSeconds(10);

    /// <summary>How long a new episode is looked for every <see cref="FirstInterval"/>, and after that every hour.</summary>
    private static readonly TimeSpan FirstDay = TimeSpan.FromDays(1), FirstWeek = TimeSpan.FromDays(8);
    private static readonly TimeSpan FirstInterval = TimeSpan.FromMinutes(15);

    /// <summary>For torrents that were replaced and wait until they have seeded for long enough, or the site has dropped them.</summary>
    private static readonly TimeSpan SeedingCheckInterval = TimeSpan.FromHours(1);

    /// <summary>Air dates change, and new episodes are announced.</summary>
    private static readonly TimeSpan AirDateCheckInterval = TimeSpan.FromDays(1);

    private static readonly TimeSpan UsualRunningTime = TimeSpan.FromMinutes(45);

    /// <summary>The status that the request has now, and when it goes on.</summary>
    /// <param name="progress">Of the same request.</param>
    public static SeasonRequest Plan(SeasonRequest request, SeasonProgress progress, ServerSettings settings, DateTimeOffset now)
    {
        request = request with { Status = progress.Status };
        var search = NextSearch(request, progress, settings.RetryHours, now);
        var alertTimes = progress.Wanted.Select(e => e.AirsAt!.Value.AddDays(settings.MissingEpisodeDays)).Where(t => t > now);
        DateTimeOffset?[] steps =
        [
            request.Downloads.Any(d => d.IsDownloading) || request.Links.Any(l => !l.IsListed) ? now + DownloadCheckInterval : null,
            request.Downloads.Any(d => d.Stage == DownloadStage.Replaced) ? now + SeedingCheckInterval : null,
            request.IsActive ? progress.NextAirsAt : null,
            request.IsActive ? alertTimes.Cast<DateTimeOffset?>().Min() : null,
            request.IsActive || search is not null ? now + AirDateCheckInterval : null,
        ];
        return request with { NextStepAt = steps.Min(), NextSearchAt = search };
    }

    /// <summary>
    /// At once after an episode has aired, and then the less often the longer that is ago. The pack is looked for in the same way
    /// after the last episode.
    /// </summary>
    private static DateTimeOffset? NextSearch(SeasonRequest request, SeasonProgress progress, int retryHours, DateTimeOffset now)
    {
        // What an admin chose may have what is missing. That is known once the torrent's files are.
        if (request.Downloads.Any(d => d is { IsChosen: true, Stage: DownloadStage.Queued })) return null;

        var airedAt = request.IsActive && progress.Wanted.Count > 0 ? progress.Wanted.Max(e => e.AirsAt)
            : progress.Replaceable.Count > 0 ? progress.LastAiredAt
            : null;
        if (airedAt is null) return null;
        return request.SearchedAt >= airedAt ? request.SearchedAt + SearchInterval(request.SearchedAt.Value - airedAt.Value, retryHours) : now;
    }

    /// <param name="age">Since the episode has aired.</param>
    public static TimeSpan SearchInterval(TimeSpan age, int retryHours) =>
        age < FirstDay ? FirstInterval
        : age < FirstWeek ? TimeSpan.FromHours(1)
        : TimeSpan.FromHours(retryHours);

    /// <summary>The missing episodes that Discord should be told about now: searched for since they aired, and still not there.</summary>
    public static IReadOnlyList<int> Overdue(SeasonRequest request, SeasonProgress progress, int missingEpisodeDays, DateTimeOffset now) =>
        !request.IsActive ? [] : progress.Wanted
            .Where(e => e.AirsAt!.Value.AddDays(missingEpisodeDays) <= now && request.SearchedAt >= e.AirsAt)
            .Select(e => e.Number)
            .Except(request.AlertedEpisodes)
            .ToList();

    /// <summary>Of a file with these episodes. Where TVDB does not say, as long as the others of the series on average.</summary>
    public static TimeSpan RunningTime(SeriesDetails details, int season, IReadOnlyList<int> episodes)
    {
        var usual = details.Episodes.Average(e => e.RuntimeMinutes) is { } minutes ? TimeSpan.FromMinutes(minutes) : UsualRunningTime;
        return episodes
            .Select(number => details.Episodes.FirstOrDefault(e => e.Season == season && e.Number == number)?.RuntimeMinutes)
            .Aggregate(TimeSpan.Zero, (sum, known) => sum + (known is null ? usual : TimeSpan.FromMinutes(known.Value)));
    }
}
