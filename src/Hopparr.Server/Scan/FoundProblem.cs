namespace Hopparr.Server.Scan;

/// <summary>Something that a scan found, whether or not it was reported before.</summary>
public sealed record FoundProblem(ReportedItem Item, ReportProblem Problem, ScanFinding Finding);
