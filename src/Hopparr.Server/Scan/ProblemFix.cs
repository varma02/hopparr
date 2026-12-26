namespace Hopparr.Server.Scan;

/// <summary>What Hopparr does about a problem that the scan found. It is saved with the report, so that it goes on after a restart.</summary>
/// <param name="Admin">Who wanted it.</param>
/// <param name="OldVersions">See <see cref="FixProblems"/>.</param>
public sealed record ProblemFix(FixStatus Status, Requester Admin, OldVersions OldVersions)
{
    /// <summary>What downloads something for it.</summary>
    public IReadOnlyList<Guid> Requests { get; init; } = [];

    /// <summary>The site has only a part of what is missing.</summary>
    public bool IsPartial { get; init; }

    /// <summary>Since when only Jellyfin is waited for, which may still have to notice what was done.</summary>
    public DateTimeOffset? DoneAt { get; init; }
}
