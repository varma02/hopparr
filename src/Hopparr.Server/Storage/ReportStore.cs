using System.Text.Json;
using Hopparr.Server.Alerts;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>What users reported about the library.</summary>
public sealed class ReportStore(Database database, AlertText alertText)
{
    public void Add(AdminReportView added) => database.InTransaction(connection =>
    {
        var report = added.Report;
        AlertStore.Add(connection, report.Id, [report.Status], alertText.Reported(added));
        return connection.Execute(
            "INSERT INTO reports VALUES ($id, $item, $problem, $message, $user, $userName, $created, $status)",
            ("$id", report.Id), ("$item", JsonSerializer.Serialize(report.Item)), ("$problem", report.Problem), ("$message", report.Message),
            ("$user", added.Reporter.UserId), ("$userName", added.Reporter.UserName), ("$created", report.CreatedAt), ("$status", report.Status));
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
        return connection.Execute("UPDATE reports SET status = $status WHERE id = $id AND status = 'Open'", ("$id", id), ("$status", status)) == 1;
    }

    private List<AdminReportView> Read(string filter, params (string, object?)[] parameters)
    {
        using var connection = database.Open();
        return connection.Query($"SELECT id, item, problem, message, user_id, user_name, created_at, status FROM reports {filter}", ReadRow, parameters);
    }

    private static AdminReportView ReadRow(SqliteDataReader row) => new(
        new ReportView(
            row.GetGuid(0),
            JsonSerializer.Deserialize<ReportedItem>(row.GetString(1))!,
            Enum.Parse<ReportProblem>(row.GetString(2)),
            row.IsDBNull(3) ? null : row.GetString(3),
            Enum.Parse<ReportStatus>(row.GetString(7)),
            DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(6))),
        new Requester(row.GetGuid(4), row.GetString(5)));
}
