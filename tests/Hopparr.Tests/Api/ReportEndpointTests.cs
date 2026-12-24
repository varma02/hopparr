using System.Net;
using System.Net.Http.Json;
using Hopparr.Server.Api;
using Hopparr.Server.Scan;
using Xunit;
using static Hopparr.Tests.TestServer;

namespace Hopparr.Tests.Api;

public sealed class ReportEndpointTests : IAsyncLifetime
{
    private static readonly ReportedItem Movie =
        new(Guid.NewGuid(), ReportedKind.Movie, "Vasrét", 2020, null, null, null, Guid.NewGuid(), 100, "tt0000100");

    private static readonly ReportedItem Episode =
        new(Guid.NewGuid(), ReportedKind.Episode, "A *folyó*", null, 1, 12, "Vége", Guid.NewGuid(), null, null);

    private readonly TestServer server = new();
    private readonly List<HttpClient> clients = [];

    public Task InitializeAsync() => server.App.StartAsync();

    public async Task DisposeAsync()
    {
        clients.ForEach(c => c.Dispose());
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Users_see_only_their_own_reports_newest_first()
    {
        var first = await ReportAsync(User, Movie, ReportProblem.Audio);
        server.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await ReportAsync(User, Episode, ReportProblem.Other, "  Hiányzik a vége  ");
        await ReportAsync(OtherUser, Movie, ReportProblem.Video);

        Assert.Equal([second, first], await Client(User).GetFromJsonAsync<ReportView[]>("/api/reports") ?? []);
        Assert.Equal((Movie, null, ReportStatus.Open), (first.Item, first.Message, first.Status));
        Assert.Equal((Episode, "Hiányzik a vége"), (second.Item, second.Message));
    }

    [Theory]
    [InlineData(ReportProblem.Other, null)]
    [InlineData(ReportProblem.Other, "  ")]
    [InlineData(ReportProblem.Audio, 1001)]
    [InlineData(ReportProblem.NoMedia, "Only for the scan")]
    public async Task A_problem_with_a_message_that_is_missing_or_too_long_or_that_only_the_scan_reports_is_refused(ReportProblem problem, object? message)
    {
        var text = message is int length ? new string('x', length) : (string?)message;

        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput,
            await Client(User).PostAsJsonAsync("/api/reports", new CreateReport(Movie, problem, text)));
        Assert.Empty(await Client(User).GetFromJsonAsync<ReportView[]>("/api/reports") ?? []);
    }

    [Theory]
    [InlineData("resolve", ReportStatus.Resolved)]
    [InlineData("ignore", ReportStatus.Ignored)]
    public async Task An_admin_closes_a_report_once(string action, ReportStatus expected)
    {
        var report = await ReportAsync(User, Movie, ReportProblem.Subtitles);
        var admin = Client(Admin);

        var closed = await ReadAsync<AdminReportView>(await admin.PostAsync($"/api/admin/reports/{report.Id}/{action}", null));

        Assert.Equal((report with { Status = expected }, User.UserId), (closed.Report, closed.Reporter?.UserId));
        Assert.Equal(expected, (await Client(User).GetFromJsonAsync<ReportView[]>("/api/reports"))!.Single().Status);
        await ErrorAsync(HttpStatusCode.Conflict, ErrorCode.WrongStatus, await admin.PostAsync($"/api/admin/reports/{report.Id}/resolve", null));
        await ErrorAsync(HttpStatusCode.NotFound, ErrorCode.ReportNotFound, await admin.PostAsync($"/api/admin/reports/{Guid.NewGuid()}/ignore", null));
    }

    [Fact]
    public async Task Admins_get_every_open_report_and_the_newest_closed_ones()
    {
        var admin = Client(Admin);
        List<Guid> ids = [];
        for (var i = 0; i < 4; i++)
        {
            ids.Add((await ReportAsync(User, Movie, ReportProblem.Video)).Id);
            server.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        foreach (var id in ids.Skip(1))
            await admin.PostAsync($"/api/admin/reports/{id}/resolve", null);

        var some = (await admin.GetFromJsonAsync<AdminReports>("/api/admin/reports?closed=2"))!;
        var all = (await admin.GetFromJsonAsync<AdminReports>("/api/admin/reports?closed=3"))!;

        Assert.Equal([ids[3], ids[2], ids[0]], some.Reports.Select(r => r.Report.Id));
        Assert.True(some.HasMore);
        Assert.Equal(4, all.Reports.Count);
        Assert.False(all.HasMore);
        await ErrorAsync(HttpStatusCode.BadRequest, ErrorCode.InvalidInput, await admin.GetAsync("/api/admin/reports?closed=-1"));
    }

    [Fact]
    public async Task Discord_gets_one_message_for_each_report_that_is_still_open()
    {
        await Client(Admin).PutAsJsonAsync("/api/admin/discord", new DiscordSettings("https://discord.com/api/webhooks/1/token"));
        var closed = await ReportAsync(User, Movie, ReportProblem.Video);
        await Client(Admin).PostAsync($"/api/admin/reports/{closed.Id}/ignore", null);
        await ReportAsync(User, Episode, ReportProblem.Audio, "Csak *angol*\n@everyone");

        var alert = Assert.Single(await server.AlertsAsync());

        Assert.Contains(@"**A \*folyó\* S01E12**", alert);
        Assert.EndsWith("\n> Csak \\*angol\\*\n> \\@everyone", alert);
        Assert.Single(await server.AlertsAsync());
    }

    [Fact]
    public async Task An_admin_scans_the_library()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(User).PostAsync("/api/admin/scan", null)).StatusCode);
        var admin = Client(Admin);
        Assert.Equal(new ScanView(false, 0, 0, null), await admin.GetFromJsonAsync<ScanView>("/api/admin/scan"));
        server.Services.Items.Add(new LibraryItem(Guid.NewGuid(), "Gone", null, null, server.Folders.Library + "/gone.mkv"));
        server.Folders.AddToLibrary("other.txt");

        await ReadAsync<ScanView>(await admin.PostAsync("/api/admin/scan", null));
        await server.Get<LibraryScan>().Running;

        Assert.Equal((1, 1), (await admin.GetFromJsonAsync<ScanView>("/api/admin/scan")) is { IsRunning: false, Total: var total, Last: { Outcome: ScanOutcome.Finished, Found: var found } } ? (total, found) : default);
        var problem = (await admin.GetFromJsonAsync<AdminReports>("/api/admin/reports?closed=0"))!.Reports.Single();
        Assert.Equal((ReportProblem.NoMedia, null), (problem.Report.Problem, problem.Reporter));
        await admin.PostAsync($"/api/admin/reports/{problem.Report.Id}/ignore", null);
    }

    private async Task<ReportView> ReportAsync(Caller caller, ReportedItem item, ReportProblem problem, string? message = null) =>
        await ReadAsync<ReportView>(await Client(caller).PostAsJsonAsync("/api/reports", new CreateReport(item, problem, message)));

    private HttpClient Client(Caller caller)
    {
        var client = new HttpClient { BaseAddress = new Uri(server.App.Urls.Single()) };
        clients.Add(client);
        client.DefaultRequestHeaders.Add(HopparrHeaders.Secret, "secret");
        client.DefaultRequestHeaders.Add(HopparrHeaders.UserId, caller.UserId.ToString());
        client.DefaultRequestHeaders.Add(HopparrHeaders.IsAdmin, caller.IsAdmin.ToString());
        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task ErrorAsync(HttpStatusCode status, ErrorCode code, HttpResponseMessage response) =>
        Assert.Equal((status, code), (response.StatusCode, (await response.Content.ReadFromJsonAsync<ApiError>())!.Code));
}
