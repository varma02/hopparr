using System.Text.Json;
using Hopparr.Server.Alerts;
using Hopparr.Server.Scan;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>What users reported about the library, and what the scan found in it.</summary>
public sealed class ReportStore(Database database, AlertText alertText)
{
    public void Add(ReportView report, Requester reporter) => database.InTransaction(connection =>
    {
        AlertStore.Add(connection, report.Id, [report.Status], alertText.Reported(report, reporter));
        return Insert(connection, new AdminReportView(report, reporter));
    });

    public AdminReportView? Find(Guid id) => Read("WHERE id = $id", ("$id", id)).SingleOrDefault();

    public IReadOnlyList<ReportView> GetByUser(Guid userId) =>
        Read("WHERE user_id = $user ORDER BY created_at DESC", ("$user", userId)).Select(r => r.Report).ToList();

    /// <summary>See <see cref="AdminReports"/>.</summary>
    public AdminReports GetNewest(int closed)
    {
        var open = Read("WHERE status = 'Open'");
        var others = Read("WHERE status <> 'Open' ORDER BY created_at DESC LIMIT $limit", ("$limit", closed + 1));
        return new AdminReports(open.Concat(others.Take(closed)).OrderByDescending(r => r.Report.CreatedAt).ToList(), others.Count > closed);
    }

    /// <returns>False when it was closed already.</returns>
    public bool TryClose(Guid id, ReportStatus status)
    {
        using var connection = database.Open();
        return Close(connection, id, status);
    }

    /// <summary>
    /// Brings the reports of earlier scans up to date: adds what is new, and resolves what is gone. Discord is not told, because the
    /// admin who started the scan sees it. What users reported is left alone.
    /// </summary>
    /// <param name="found">Everything that a scan found.</param>
    /// <param name="uncheckedItems">The movies and series that it knows nothing about.</param>
    /// <returns>How many are new, and how many are gone.</returns>
    public (int Added, int Resolved) Save(IReadOnlyList<FoundProblem> found, IReadOnlySet<Guid> uncheckedItems, DateTimeOffset now) =>
        database.InTransaction(connection =>
        {
            var earlier = Read(connection, "WHERE finding IS NOT NULL AND status IN ('Open', 'Ignored')");
            var ignored = earlier.Where(r => r.Report.Status == ReportStatus.Ignored).ToLookup(KeyOf, r => r.Finding!);
            var open = earlier.Where(r => r.Report.Status == ReportStatus.Open).ToDictionary(KeyOf);

            var added = 0;
            foreach (var problem in found)
            {
                var key = (problem.Problem, problem.Item.PosterItemId, problem.Item.Season);
                if (WithoutIgnored(problem.Finding, ignored[key].ToList()) is not { } finding) continue;
                if (open.Remove(key, out var known))
                {
                    connection.Execute("UPDATE reports SET finding = $finding WHERE id = $id", ("$id", known.Report.Id), ("$finding", JsonSerializer.Serialize(finding)));
                    continue;
                }
                var report = new ReportView(Guid.NewGuid(), problem.Item, problem.Problem, Message: null, ReportStatus.Open, now);
                added += Insert(connection, new AdminReportView(report, Reporter: null, finding));
            }

            var gone = open.Values.Where(r => !uncheckedItems.Contains(r.Report.Item.PosterItemId)).ToList();
            gone.ForEach(r => Close(connection, r.Report.Id, ReportStatus.Resolved));
            return (added, gone.Count);

            static (ReportProblem, Guid, int?) KeyOf(AdminReportView view) => (view.Report.Problem, view.Report.Item.PosterItemId, view.Report.Item.Season);
        });

    /// <summary>Null when an admin has ignored all of it.</summary>
    private static ScanFinding? WithoutIgnored(ScanFinding finding, IReadOnlyList<ScanFinding> ignored)
    {
        if (ignored.Count == 0) return finding;
        var left = finding with
        {
            Numbers = finding.Numbers.Except(ignored.SelectMany(i => i.Numbers)).ToList(),
            Files = finding.Files.Except(ignored.SelectMany(i => i.Files)).ToList(),
        };
        return left.Numbers.Count + left.Files.Count > 0 ? left : null;
    }

    private static int Insert(SqliteConnection connection, AdminReportView added)
    {
        var report = added.Report;
        return connection.Execute(
            "INSERT INTO reports VALUES ($id, $item, $problem, $message, $user, $userName, $created, $status, $finding)",
            ("$id", report.Id), ("$item", JsonSerializer.Serialize(report.Item)), ("$problem", report.Problem), ("$message", report.Message),
            ("$user", added.Reporter?.UserId), ("$userName", added.Reporter?.UserName), ("$created", report.CreatedAt), ("$status", report.Status),
            ("$finding", added.Finding is null ? null : JsonSerializer.Serialize(added.Finding)));
    }

    private static bool Close(SqliteConnection connection, Guid id, ReportStatus status) =>
        connection.Execute("UPDATE reports SET status = $status WHERE id = $id AND status = 'Open'", ("$id", id), ("$status", status)) == 1;

    private List<AdminReportView> Read(string filter, params (string, object?)[] parameters)
    {
        using var connection = database.Open();
        return Read(connection, filter, parameters);
    }

    private static List<AdminReportView> Read(SqliteConnection connection, string filter, params (string, object?)[] parameters) => connection.Query(
        $"SELECT id, item, problem, message, user_id, user_name, created_at, status, finding FROM reports {filter}", ReadRow, parameters);

    private static AdminReportView ReadRow(SqliteDataReader row) => new(
        new ReportView(
            row.GetGuid(0),
            row.Json<ReportedItem>("item"),
            row.Name<ReportProblem>("problem")!.Value,
            row.Text("message"),
            row.Name<ReportStatus>("status")!.Value,
            row.Time("created_at")!.Value),
        row.Text("user_name") is { } name ? new Requester(row.GetGuid(4), name) : null,
        row.Text("finding") is null ? null : row.Json<ScanFinding>("finding"));
}
