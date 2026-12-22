namespace Hopparr.Server.Library;

/// <summary>The movie was not imported, and the library is unchanged unless the reason is <see cref="ImportFailure.FileSystem"/>.</summary>
public sealed class ImportException(ImportFailure reason, string detail, Exception? inner = null) : Exception(detail, inner)
{
    public ImportFailure Reason { get; } = reason;
}
