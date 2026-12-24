using Hopparr.Server.Library;
using Hopparr.Server.Shows;
using Xunit;

namespace Hopparr.Tests.Shows;

public sealed class SeasonScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly Series Show = new(42, "tt0000200", "A sorozat", "The Show", "The Show", "en", 2020, null);

    [Theory]
    [InlineData(0, 15)]
    [InlineData(23.9, 15)]
    [InlineData(24, 60)]
    [InlineData(191, 60)]
    [InlineData(192, 360)]
    [InlineData(9999, 360)]
    public void The_longer_an_episode_is_missing_the_less_often_it_is_searched(double hours, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), SeasonSchedule.SearchInterval(TimeSpan.FromHours(hours), retryHours: 6));

    [Theory]
    [InlineData(-1, null, RequestStatus.Searching, 0)]      // The first search.
    [InlineData(-1, -0.1, RequestStatus.NotFound, 9)]       // 6 minutes ago: in 9 minutes.
    [InlineData(-1, -2.0, RequestStatus.NotFound, 0)]       // It has aired since the last search.
    [InlineData(-48, -0.5, RequestStatus.NotFound, 30)]
    [InlineData(-1000, -1.0, RequestStatus.NotFound, 300)]
    [InlineData(5, null, RequestStatus.Airing, null)]
    public void A_missing_episode_decides_when_to_search(double airsInHours, double? searchedInHours, RequestStatus status, int? searchInMinutes)
    {
        var request = Request() with { SearchedAt = searchedInHours is { } hours ? Now.AddHours(hours) : null };
        var details = Details(Now.AddHours(airsInHours));

        var next = Plan(request, details, []);

        Assert.Equal(status, next.Status);
        Assert.Equal(searchInMinutes is { } minutes ? Now.AddMinutes(minutes) : null, next.NextSearchAt);
        Assert.Equal(airsInHours > 0 ? Now.AddHours(airsInHours) : airsInHours == -1 ? Now.AddHours(23) : Now.AddDays(1), next.NextStepAt);
    }

    [Fact]
    public void A_season_without_dates_is_looked_at_every_day()
    {
        var next = Plan(Request(), Details([null]), []);
        Assert.Equal((RequestStatus.Airing, Now.AddDays(1), null), (next.Status, next.NextStepAt, next.NextSearchAt));
    }

    [Fact]
    public void An_episode_is_overdue_only_after_a_search_and_once()
    {
        var details = Details(Now.AddDays(-3), Now.AddHours(-2));
        var request = Request();
        Assert.Empty(Overdue(request));
        Assert.Empty(Overdue(request with { SearchedAt = Now.AddDays(-4) }));
        Assert.Equal([1], Overdue(request with { SearchedAt = Now }));
        Assert.Empty(Overdue(request with { SearchedAt = Now, AlertedEpisodes = [1] }));

        IReadOnlyList<int> Overdue(SeasonRequest r) => SeasonSchedule.Overdue(r, new SeasonProgress(details, 1, r, [], Now), 1, Now);
    }

    [Fact]
    public void A_choice_of_an_admin_wins_over_what_comes_first()
    {
        var link = new LinkedEpisode([1], "/media/1.mkv", "/downloads/auto.mkv", IsComplete: true, IsListed: true);
        var request = Request()
            .With(new SeasonRelease("auto", "x", IsPack: false, [1]) { Hash = "a", Stage = DownloadStage.Started })
            .With(new SeasonRelease("chosen", "y", IsPack: false, [1]) { Hash = "b", Stage = DownloadStage.Started, IsChosen = true });

        request = request.Link("auto", link);
        Assert.Equal([1], request.Find("chosen")!.Pending);
        request = request.Link("chosen", link with { Target = "/downloads/chosen.mkv" });
        Assert.Equal((DownloadStage.Replaced, 0), (request.Find("auto")!.Stage, request.Find("auto")!.Links.Count));

        // In the other order, the first one has nothing to bring any more.
        request = Request()
            .With(new SeasonRelease("auto", "x", IsPack: false, [1, 2]) { Hash = "a", Stage = DownloadStage.Started })
            .With(new SeasonFiles("b", "y", [1], [new("y.mkv", 1)]) { Stage = DownloadStage.Started })
            .Link("files of b", link);
        Assert.Equal([2], request.Find("auto")!.Pending);
        // A torrent that is not Hopparr's is only forgotten.
        Assert.Null(request.With(new SeasonRelease("pack", "z", IsPack: true, []) { IsChosen = true }).Link("pack", link).Find("files of b"));
    }

    [Theory]
    [InlineData(new[] { 1 }, 50)]
    [InlineData(new[] { 2 }, 45)]
    [InlineData(new[] { 1, 2 }, 95)]
    public void Running_times_that_are_not_known_are_the_series_average(int[] episodes, int minutes)
    {
        var details = new SeriesDetails(Show, false, null, null, [Episode(1, 50), Episode(2, null), Episode(3, 40)]);
        Assert.Equal(TimeSpan.FromMinutes(minutes), SeasonSchedule.RunningTime(details, 1, episodes));
        Assert.Equal(TimeSpan.FromMinutes(45), SeasonSchedule.RunningTime(details with { Episodes = [] }, 1, [1]));

        static Episode Episode(int number, int? runtime) => new(1, number, null, null, runtime, false);
    }

    private static SeasonRequest Request() => new(Guid.NewGuid(), Show, 1, [], Now, RequestStatus.Searching, null);

    private static SeriesDetails Details(params DateTimeOffset?[] airsAt) => new(
        Show, false, null, null, airsAt.Select((at, index) => new Episode(1, index + 1, null, at, 40, false)).Append(new Episode(1, 99, null, null, 40, false)).ToList());

    private static SeasonRequest Plan(SeasonRequest request, SeriesDetails details, LibraryEpisode[] library) =>
        SeasonSchedule.Plan(request, new SeasonProgress(details, 1, request, library, Now), ServerSettings.Default, Now);
}
