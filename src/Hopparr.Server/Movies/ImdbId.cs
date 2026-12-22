using System.Text.RegularExpressions;

namespace Hopparr.Server.Movies;

public static partial class ImdbId
{
    /// <summary>The ID, form "tt1234567", when the text is one or is the address of a page on IMDb; else null.</summary>
    public static string? In(string? text) =>
        Pattern().Match(text?.Trim() ?? "") is { Success: true } match ? match.Groups[1].Value.ToLowerInvariant() : null;

    [GeneratedRegex(@"^(?:\S*\bimdb\.com/\S*)?\b(tt\d{7,10})\b(?:[/?#]\S*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();
}
