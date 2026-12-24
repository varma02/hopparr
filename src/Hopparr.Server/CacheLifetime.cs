namespace Hopparr.Server;

public static class CacheLifetime
{
    /// <summary>Of a search for movies or series: for going back to it, and for several users who look for the same.</summary>
    public static readonly TimeSpan Search = TimeSpan.FromMinutes(10);
}
