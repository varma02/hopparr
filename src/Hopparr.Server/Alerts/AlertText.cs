using System.Text.RegularExpressions;
using Hopparr.Server.Requests;

namespace Hopparr.Server.Alerts;

/// <summary>The Discord messages, in Hungarian. Everything that comes from outside is escaped.</summary>
public static partial class AlertText
{
    public const string Test = "✅ A Hopparr értesítései működnek.";

    public static string WaitingForApproval(MovieRequest request) =>
        $"✋ {Movie(request)}: túllépi a keretét, ezért a kérés a jóváhagyásodra vár az admin felületen.";

    /// <param name="releases">How many releases of the movie the site has.</param>
    public static string NotFound(MovieRequest request, int releases) =>
        $"🔎 {Movie(request)}: nem találtam megfelelő kiadást " +
        (releases == 0 ? "(egyetlen kiadás sincs fent). " : $"({releases} kiadás van fent, de egyik sem felel meg). ") +
        "Tovább keresem, vagy válassz egyet az admin felületen.";

    public static string Failed(MovieRequest request, FailureReason reason) =>
        $"❌ {Movie(request)}: " + reason switch
        {
            FailureReason.QBittorrentRefused => "a qBittorrent visszautasította a kérést.",
            FailureReason.TorrentMissing => "a torrent eltűnt a qBittorrentből.",
            FailureReason.TorrentBroken => "a qBittorrent hibát jelez a torrentnél, vagy hiányoznak a fájljai.",
            FailureReason.ImportFailed => "a letöltött filmet nem sikerült betenni a könyvtárba.",
            _ => "váratlan hiba történt.",
        } + " A részletek az admin felületen vannak.";

    public static string LoginRequired(string siteId) =>
        $"🔑 {Escape(siteId)}: új bejelentkezés kell. Add meg a 2FA kódot az admin felületen; addig a keresések várnak.";

    public static string LayoutChanged(string siteId) =>
        $"⚠️ {Escape(siteId)}: az oldal váratlan választ adott, valószínűleg megváltozott. Amíg ez így van, nem tudok rajta keresni.";

    public static string LibraryBroken(string detail) =>
        $"📁 A letöltéseket nem tudom betenni a könyvtárba: {Escape(detail)}. Ellenőrizd a csatolt mappákat; addig a kész letöltések várnak.";

    public static string CredentialsRefused(string service) =>
        $"🔒 {service}: elutasította a Hopparr API kulcsát. Ellenőrizd a beállítását; addig a kérések várnak.";

    public static string Unreachable(string service) =>
        $"🔌 {service}: legalább fél órája nem érhető el. Addig a kérések várnak.";

    private static string Movie(MovieRequest request) =>
        $"**{Escape(request.Movie.HungarianTitle)}** ({request.Movie.Year}), kérte: {string.Join(", ", request.Requesters.Select(r => Escape(r.UserName)))}";

    /// <summary>Discord takes a backslash before any punctuation as "show this character as it is".</summary>
    private static string Escape(string text) => Punctuation().Replace(text, @"\$0");

    [GeneratedRegex(@"[^\w\s]|_")]
    private static partial Regex Punctuation();
}
