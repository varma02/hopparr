using System.Globalization;

namespace Hopparr.Server.Library;

/// <param name="Suffix">What follows the video's base name in the library, in Jellyfin's form: ".hu.forced.srt".</param>
public sealed record Subtitle(string Path, string Suffix)
{
    private static readonly HashSet<string> Extensions = [".srt", ".ass", ".ssa", ".sub", ".idx"];
    private static readonly HashSet<string> ForcedFlags = ["forced", "foreign"];
    private static readonly HashSet<string> HearingImpairedFlags = ["sdh", "cc", "hi"];
    private static readonly Dictionary<string, string> LanguageCodes = BuildLanguageCodes();

    public static bool IsSubtitle(string path) => Extensions.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    /// <summary>"hu" for "hun", "hungarian" and "magyar"; null for a word that is not a language.</summary>
    public static string? LanguageCode(string word) => LanguageCodes.GetValueOrDefault(word.ToLowerInvariant());

    /// <summary>Picks the subtitles from a torrent's files and gives each a distinct suffix.</summary>
    public static IReadOnlyList<Subtitle> Find(IEnumerable<string> files, string videoPath)
    {
        var videoName = System.IO.Path.GetFileNameWithoutExtension(videoPath);
        var result = new List<Subtitle>();
        var usedSuffixes = new HashSet<string>();

        // An .idx and its .sub differ only in extension and must keep the same name. Sorting makes repeated imports agree.
        var groups = files.Where(IsSubtitle)
            .GroupBy(f => System.IO.Path.ChangeExtension(f, null))
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var suffix = SuffixFor(System.IO.Path.GetFileName(group.Key), videoName);
            var unique = suffix;
            for (var n = 2; !usedSuffixes.Add(unique); n++)
                unique = $"{suffix}.{n}";
            result.AddRange(group.Select(f => new Subtitle(f, unique + System.IO.Path.GetExtension(f).ToLowerInvariant())));
        }
        return result;
    }

    private static string SuffixFor(string name, string videoName)
    {
        // Words of the release name itself are not language names: "It.2017.srt" is not Italian.
        var rest = name.StartsWith(videoName, StringComparison.OrdinalIgnoreCase) ? name[videoName.Length..] : name;
        var words = rest.ToLowerInvariant().Split(['.', '-', '_', ' ', '(', ')', '[', ']'], StringSplitOptions.RemoveEmptyEntries);

        var forced = words.Any(ForcedFlags.Contains);
        var hearingImpaired = words.Any(HearingImpairedFlags.Contains);
        var lastWord = words.LastOrDefault(w => !ForcedFlags.Contains(w) && !HearingImpairedFlags.Contains(w));
        var language = lastWord is null ? null : LanguageCode(lastWord);

        return (language is null ? "" : $".{language}") + (forced ? ".forced" : "") + (hearingImpaired ? ".sdh" : "");
    }

    /// <summary>Maps "hu", "hun", "hungarian" and "magyar" to "hu", and so on for every language .NET knows.</summary>
    private static Dictionary<string, string> BuildLanguageCodes()
    {
        var codes = new Dictionary<string, string> { ["angol"] = "en" };
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures).Where(c => c.Name.Length == 2))
        {
            foreach (var word in new[] { culture.Name, culture.ThreeLetterISOLanguageName, culture.EnglishName, culture.NativeName })
                codes.TryAdd(word.ToLowerInvariant(), culture.Name);
        }
        return codes;
    }
}
