using System.Text.Json;
using System.Text.RegularExpressions;
using Hopparr.Server.Movies;
using Hopparr.Server.Requests;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Alerts;

/// <summary>
/// The Discord messages, from the "discord" part of the files in translations/, in the language that the admin chose.
/// Everything that comes from outside is escaped.
/// </summary>
public sealed partial class AlertText(SettingsStore settings)
{
    private const string Fallback = "en";
    private const string Folder = "translations/";

    private static readonly Dictionary<string, Dictionary<string, string>> Translations = typeof(AlertText).Assembly
        .GetManifestResourceNames()
        .Where(name => name.StartsWith(Folder, StringComparison.Ordinal))
        .ToDictionary(name => name[Folder.Length..], Read);

    public static IReadOnlyCollection<string> Languages => Translations.Keys;

    public string Test => Text("test");

    public string WaitingForApproval(MovieRequest request) => Text("waitingForApproval", ("movie", Movie(request)));

    /// <param name="releases">How many releases of the movie the site has.</param>
    public string NotFound(MovieRequest request, int releases) =>
        Text(releases == 0 ? "noReleases" : "noSuitableRelease", ("movie", Movie(request)), ("count", $"{releases}"));

    public string Failed(MovieRequest request, FailureReason reason) => Text($"failed{reason}", ("movie", Movie(request)));

    public string Reported(AdminReportView added)
    {
        var item = added.Report.Item;
        var number = (item.Season is { } season ? $"S{season:00}" : "") + (item.Episode is { } episode ? $"E{episode:00}" : "");
        return Text(
            "reported",
            ("title", $"{Escape(item.Title)} {number}".TrimEnd()),
            ("name", Escape(added.Reporter.UserName)),
            ("problem", Text($"problem{added.Report.Problem}")),
            ("message", added.Report.Message is { } message ? "\n> " + Escape(message).ReplaceLineEndings("\n> ") : ""));
    }

    public string LoginRequired(string siteId) => Text("loginRequired", ("site", Escape(siteId)));

    public string LayoutChanged(string siteId) => Text("layoutChanged", ("site", Escape(siteId)));

    public string LibraryBroken(string folder, string detail) =>
        Text("libraryBroken", ("folder", Escape(folder)), ("detail", Escape(detail)));

    public string CredentialsRefused(string service) => Text("credentialsRefused", ("service", service));

    public string Unreachable(string service) => Text("unreachable", ("service", service));

    private string Movie(MovieRequest request) => Text("movie",
        ("title", Escape(request.Movie.TitleIn(settings.Get().AlertLanguage == "hu" ? Language.Hungarian : Language.English))),
        ("year", $"{request.Movie.Year}"),
        ("names", string.Join(", ", request.Requesters.Select(r => Escape(r.UserName)))));

    /// <summary>In one pass, so that braces in a value are left alone.</summary>
    private string Text(string key, params (string Name, string Value)[] values)
    {
        var template = Translations.GetValueOrDefault(settings.Get().AlertLanguage)?.GetValueOrDefault(key) ?? Translations[Fallback][key];
        return Placeholder().Replace(template, match => values.Single(v => v.Name == match.Groups[1].Value).Value);
    }

    private static Dictionary<string, string> Read(string resource)
    {
        using var stream = typeof(AlertText).Assembly.GetManifestResourceStream(resource)!;
        using var file = JsonDocument.Parse(stream);
        return file.RootElement.TryGetProperty("discord", out var texts) ? texts.Deserialize<Dictionary<string, string>>()! : [];
    }

    /// <summary>Discord takes a backslash before any punctuation as "show this character as it is".</summary>
    private static string Escape(string text) => Punctuation().Replace(text, @"\$0");

    [GeneratedRegex(@"[^\w\s]|_")]
    private static partial Regex Punctuation();

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
