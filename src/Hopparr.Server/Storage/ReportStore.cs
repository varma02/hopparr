using System.Text.Json;
using Hopparr.Server.Alerts;
using Hopparr.Server.Scan;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>What users reported about the library, and what the scan found in it.</summary>
public sealed class ReportStore(Database database, AlertText alertText)
{
    private const string Columns = "id, item, problem, message, user_id, user_name, created_at, status, finding, fix";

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
    /// <param name="found">Everything that was found.</param>
    /// <param name="wasChecked">Whether a movie or series was looked at. Nothing is resolved for the others.</param>
    /// <returns>How many are new, and how many are gone.</returns>
    public (int Added, int Resolved) Save(IReadOnlyList<FoundProblem> found, Predicate<ReportedItem> wasChecked, DateTimeOffset now) =>
        database.InTransaction(connection =>
        {
            var earlier = Read(connection, "WHERE finding IS NOT NULL AND status IN ('Open', 'Ignored')").ToLookup(r => r.Report.Status);
            var open = earlier[ReportStatus.Open].ToList();

            var added = 0;
            foreach (var problem in found)
            {
                var known = open.Find(r => problem.IsSameAs(r.Report));
                if (known is null && problem.IsRequested) continue;
                var ignored = earlier[ReportStatus.Ignored].Where(r => problem.IsSameAs(r.Report)).Select(r => r.Finding!).ToList();
                var requested = problem.RequestedSeasons.Except(known?.Finding!.Numbers ?? []).ToList();
                if (requested.Count > 0) ignored.Add(new ScanFinding(requested, [], []));
                if (WithoutIgnored(problem.Finding, ignored) is not { } finding) continue;
                if (known is not null)
                {
                    open.Remove(known);
                    // Jellyfin gives a movie a new ID when its folder gets another name.
                    connection.Execute(
                        "UPDATE reports SET item = $item, finding = $finding WHERE id = $id",
                        ("$id", known.Report.Id), ("$item", JsonSerializer.Serialize(problem.Item)), ("$finding", JsonSerializer.Serialize(finding)));
                    continue;
                }
                var report = new ReportView(Guid.NewGuid(), problem.Item, problem.Problem, Message: null, ReportStatus.Open, now);
                added += Insert(connection, new AdminReportView(report, Reporter: null, finding));
            }

            // The fix itself finds out whether it has solved the problem.
            var gone = open.Where(r => wasChecked(r.Report.Item) && r.Fix is not (FixStatus.Waiting or FixStatus.Running)).ToList();
            gone.ForEach(r => Close(connection, r.Report.Id, ReportStatus.Resolved));
            return (added, gone.Count);
        });

    /// <summary>Null when an admin has ignored all of it.</summary>
    private static ScanFinding? WithoutIgnored(ScanFinding finding, IReadOnlyList<ScanFinding> ignored)
    {
        if (ignored.Count == 0) return finding;
        var files = finding.Files.Except(ignored.SelectMany(i => i.Files)).ToList();
        var left = finding with
        {
            Numbers = finding.Numbers.Except(ignored.SelectMany(i => i.Numbers)).ToList(),
            Files = files,
            Folder = files.Count > 0 ? finding.Folder : null,
            Blocked = finding.Blocked.Except(ignored.SelectMany(i => i.Blocked)).ToList(),
        };
        return left.Numbers.Count + left.Files.Count + left.Blocked.Count > 0 ? left : null;
    }

    /// <summary>For files of the library that were moved, so that what an admin has ignored about them stays ignored.</summary>
    /// <param name="moves">New paths by the old ones.</param>
    public void MovePaths(IReadOnlyDictionary<string, string> moves) => database.InTransaction(connection =>
    {
        foreach (var report in Read(connection, "WHERE finding IS NOT NULL AND status <> 'Resolved'").Where(r => r.Finding!.Files.Any(moves.ContainsKey)))
        {
            var finding = report.Finding! with { Files = report.Finding.Files.Select(f => moves.GetValueOrDefault(f, f)).ToList() };
            connection.Execute("UPDATE reports SET finding = $finding WHERE id = $id", ("$id", report.Report.Id), ("$finding", JsonSerializer.Serialize(finding)));
        }
        return true;
    });

    /// <summary>The fixes that are not done yet, in the order of the reports.</summary>
    public IReadOnlyList<(AdminReportView Report, ProblemFix Fix)> GetFixes()
    {
        using var connection = database.Open();
        return connection.Query(
            $"SELECT {Columns} FROM reports WHERE status = 'Open' AND fix ->> 'Status' IN ('Waiting', 'Running') ORDER BY rowid",
            row => (ReadRow(row), row.Json<ProblemFix>("fix")));
    }

    /// <summary>Does nothing when the report is closed.</summary>
    public void SaveFix(Guid id, ProblemFix fix)
    {
        using var connection = database.Open();
        connection.Execute("UPDATE reports SET fix = $fix WHERE id = $id AND status = 'Open'", ("$id", id), ("$fix", JsonSerializer.Serialize(fix)));
    }

    private static int Insert(SqliteConnection connection, AdminReportView added)
    {
        var report = added.Report;
        return connection.Execute(
            "INSERT INTO reports VALUES ($id, $item, $problem, $message, $user, $userName, $created, $status, $finding, NULL)",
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
        $"SELECT {Columns} FROM reports {filter}", ReadRow, parameters);

    private static AdminReportView ReadRow(SqliteDataReader row) => new(
        new ReportView(
            row.GetGuid(0),
            row.Json<ReportedItem>("item"),
            row.Name<ReportProblem>("problem")!.Value,
            row.Text("message"),
            row.Name<ReportStatus>("status")!.Value,
            row.Time("created_at")!.Value),
        row.Text("user_name") is { } name ? new Requester(row.GetGuid(4), name) : null,
        row.Text("finding") is null ? null : row.Json<ScanFinding>("finding"))
    {
        Fix = row.Text("fix") is null ? null : row.Json<ProblemFix>("fix").Status,
    };
}
