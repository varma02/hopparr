using System.Text.RegularExpressions;

namespace Hopparr.Server.Sites.NCore;

/// <summary>
/// Reads languages and picture size from an NFO, MediaInfo or BDInfo text, or from a description. All of them announce tracks in one of
/// these ways, whatever the decoration around them:
/// <list type="bullet">
/// <item>a label with the languages: "AUDiO....: Hungarian DD 5.1", "#04 SUB.HUN....SUBRIP";</item>
/// <item>a heading ("AUDIO", "Hang #1") followed by a "Language" label, or by a "Title" that is just a language;</item>
/// <item>a heading or label followed by unlabelled lines, one or more tracks on each;</item>
/// <item>a line that is a full audio track by itself: "Angol AC3 5.1 448 Kbit";</item>
/// <item>the sentence "Magyar feliratot is tartalmaz".</item>
/// </list>
/// A language only counts at the start of an item in such a place, so prose is ignored. What is not understood is
/// left out: a language wrongly reported would cause a wrong download. For the same reason forced-only subtitles and
/// commentaries do not count.
/// </summary>
internal static partial class TechInfoParser
{
    private enum TrackList { Closed, Announced, Started }

    private static readonly Dictionary<string, string> LanguageCodes = new (string Code, string Names)[]
    {
        ("hu", "hungarian magyar hun hu"),
        ("en", "english angol eng en"),
        ("de", "german nemet ger deu"),
        ("fr", "french francia fre fra"),
        ("es", "spanish spanyol spa"),
        ("it", "italian olasz ita"),
        ("pt", "portuguese portugal por"),
        ("nl", "dutch holland dut nld"),
        ("pl", "polish lengyel pol"),
        ("cs", "czech cseh cze ces"),
        ("sk", "slovak szlovak slo slk"),
        ("sl", "slovenian szloven slv"),
        ("hr", "croatian horvat hrv"),
        ("sr", "serbian szerb srp"),
        ("ro", "romanian roman rum ron"),
        ("bg", "bulgarian bolgar bul"),
        ("el", "greek gorog gre ell"),
        ("tr", "turkish torok tur"),
        ("ru", "russian orosz rus"),
        ("uk", "ukrainian ukran ukr"),
        ("sv", "swedish sved swe"),
        ("no", "norwegian norveg nor"),
        ("da", "danish dan"),
        ("fi", "finnish finn fin"),
        ("ar", "arabic arab ara"),
        ("he", "hebrew heber heb"),
        ("hi", "hindi hin"),
        ("th", "thai tha"),
        ("id", "indonesian indonez"),
        ("ms", "malay malaj"),
        ("vi", "vietnamese vietnami vie"),
        ("ja", "japanese japan jap jpn"),
        ("ko", "korean koreai kor"),
        ("zh", "chinese kinai chi zho"),
    }.SelectMany(l => l.Names.Split(' ').Select(name => (name, l.Code))).ToDictionary(l => l.name, l => l.Code);

    private static readonly string LanguageNames = string.Join('|', LanguageCodes.Keys);

    /// <summary>
    /// A language where an item starts: at the beginning, after a separator or right after another language. Only
    /// ticked boxes, counts such as "2x", technical words ("DDP5.1 640 kbps") and one adjective may precede it.
    /// The atomic group keeps the search fast on long lines.
    /// </summary>
    private static readonly Regex TrackStart = new(
        @$"(?:^|[,/|&+;:]|\s{{2,}}|(?=\[)|\b(?:and|es)\b|(?<=\b(?:{LanguageNames}) )(?=[a-z]))"
        + @"(?>(?:\[x\]|\[(?=\w)|\d+x(?=[a-z])|\b\w*\d\w*\b|\b(?:ddp?|dts|hd|ma|truehd|atmos|aac|flac|l?pcm|opus|[km]bps|khz|ch|srt|sup|pgs|int|ext)\b|[^\w\[,/|&+;:])*)"
        + @$"(?<track>(?:(?:traditional|simplified|brazilian|full|teljes|forced)[ :]+)?(?<language>{LanguageNames})(?![a-z]))");

    public static TechInfo Parse(string text)
    {
        var audio = new HashSet<string>();
        var subtitles = new HashSet<string>();
        int? width = null, height = null;
        HashSet<string>? section = null;
        var list = TrackList.Closed;
        string language = "", title = "", type = ""; // of the track being described by labels
        var headingHasLanguages = false;

        var lines = text.Split('\n').Select(Clean).ToList();
        foreach (var line in lines)
        {
            if (QuotedNfoPattern().IsMatch(line))
                break;

            if (!line.Any(char.IsLetterOrDigit))
            {
                if (list == TrackList.Started)
                    list = TrackList.Closed;
                continue;
            }

            var labelled = LabelPattern().Match(line);
            var label = labelled.Success ? labelled.Groups["label"].Value : line;
            var value = labelled.Groups["value"].Value;
            var heading = HeadingPattern().Match(label);
            var qualifier = heading.Groups["qualifier"].Value;

            if (heading.Success && IsFullTrack(qualifier) && !(labelled.Success ? SourcePattern() : ProsePattern()).IsMatch(qualifier))
            {
                EndSection();
                section = heading.Groups["audio"].Success ? audio : subtitles;
                headingHasLanguages = TrackStart.IsMatch($"{qualifier},{value}");
                if (headingHasLanguages)
                    language = $"{qualifier},{value}";
                list = value == "" ? TrackList.Announced : TrackList.Started;
            }
            else if (labelled.Success)
            {
                list = TrackList.Closed;
                switch (label)
                {
                    case "width" or "szelesseg":
                        width ??= Pixels(value);
                        break;
                    case "height" or "magassag":
                        height ??= Pixels(value);
                        break;
                    case "title" or "cim":
                        title = value;
                        break;
                    case "type" or "tipus":
                        type = value;
                        break;
                    case "forced" when value is "yes" or "igen":
                        type = "forced";
                        break;
                    // "Magyar.......: [x]", a table of all languages.
                    case var _ when section is not null && value.StartsWith("[x]") && AddLanguages(section, label):
                        break;
                    // After "Subtitles: English", a "Language" label is about something else, such as the movie.
                    case var _ when !headingHasLanguages && (label.StartsWith("language") || label.StartsWith("nyelv")):
                        if (language != "")
                            EndTrack();
                        language = value;
                        break;
                }
            }
            else
            {
                if (AudioTrackPattern().Match(line) is { Success: true } track && LanguageCodes.ContainsKey(track.Groups[1].Value))
                {
                    EndSection();
                    section = audio;
                    list = TrackList.Started;
                }

                if (section is not null && list != TrackList.Closed && AddLanguages(section, line))
                    list = TrackList.Started;
                else if (ContainsPattern().Match(line) is { Success: true } sentence && LanguageCodes.TryGetValue(sentence.Groups[1].Value, out var contained))
                {
                    EndSection();
                    (sentence.Groups["audio"].Success ? audio : subtitles).Add(contained);
                }
                else if (!IsPartOfTable(line))
                    EndSection();
            }
        }
        EndSection();

        if (width is null && lines.Select(l => ResolutionPattern().Match(l)).FirstOrDefault(m => m.Success) is { } size)
            (width, height) = (int.Parse(size.Groups[1].Value), int.Parse(size.Groups[2].Value));

        return new TechInfo(audio, subtitles, width, height);

        void EndSection()
        {
            EndTrack();
            section = null;
            list = TrackList.Closed;
        }

        void EndTrack()
        {
            if (language == "" && LanguageCodes.ContainsKey(title))
                language = title;

            if (section is not null && IsFullTrack(title))
            {
                // "LANGUAGE: Hungarian | English" above "TYPE: Forced | Full" describes two tracks.
                var languages = ColumnPattern().Split(language);
                var types = ColumnPattern().Split(type);
                if (languages.Length != types.Length)
                    (languages, types) = ([language], [type]);

                foreach (var (names, kind) in languages.Zip(types))
                {
                    if (IsFullTrack(kind))
                        AddLanguages(section, names);
                }
            }
            language = title = type = "";
        }
    }

    /// <summary>
    /// Whether a line without a language can stand among the tracks: BDInfo's column headings, those of a table with tick
    /// boxes ("DTS  5.1  2.0"), or a row of such a table in which nothing is ticked.
    /// </summary>
    private static bool IsPartOfTable(string line) =>
        line.Contains("language") || TechnicalPattern().IsMatch(line) || EmptyBoxPattern().IsMatch(line);

    /// <summary>
    /// Lower case, no accents, no box drawing, columns two spaces apart, "kbps" for "kb/s", starting at the first
    /// meaningful character.
    /// </summary>
    private static string Clean(string line)
    {
        line = TickedBoxPattern().Replace(FormattingPattern().Replace(line, ""), "[x]");
        line = ColumnPattern().Replace(DrawingPattern().Replace(line, "  "), "  ");
        return LeadingDecorationPattern().Replace(line, "").TrimEnd().Fold().Replace("b/s", "bps");
    }

    /// <summary>Adds the language of every full track that starts with one. False when no language was named.</summary>
    private static bool AddLanguages(HashSet<string> languages, string items)
    {
        // "HUN  Full[-]  Forced[-]": the language is part of the template and nothing is ticked.
        if (EmptyBoxPattern().IsMatch(items) && !items.Contains("[x]"))
            return false;

        items = EmptyBoxPattern().Replace(items, "");
        var tracks = TrackStart.Matches(items);
        for (var i = 0; i < tracks.Count; i++)
        {
            var end = i + 1 < tracks.Count ? tracks[i + 1].Groups["track"].Index : items.Length;
            if (IsFullTrack(items[tracks[i].Groups["track"].Index..end]))
                languages.Add(LanguageCodes[tracks[i].Groups["language"].Value]);
        }
        return tracks.Count > 0;
    }

    /// <summary>
    /// Not a commentary and not forced only. "Hungarian + Forced" and "Hungarian Forced &amp; Full" have both kinds,
    /// "Hungarian forced" and "hun,forced" do not.
    /// </summary>
    private static bool IsFullTrack(string description) =>
        !NotATrackPattern().IsMatch(description)
        && (!ForcedPattern().IsMatch(description) || FullPattern().IsMatch(description));

    /// <summary>"1 920 pixels" is 1920.</summary>
    private static int? Pixels(string value) =>
        int.TryParse(string.Concat(value.Where(char.IsDigit)), out var pixels) ? pixels : null;

    [GeneratedRegex(@"\[\s*[^\s\-\]]\s*\]")]
    private static partial Regex TickedBoxPattern();

    /// <summary>The tags of a forum post: "[color=#3774F6][b]Audio Info[/b][/color]".</summary>
    [GeneratedRegex(@"\[/?(?:b|i|u|color|size|font|center|quote|url|img)(?:=[^\]]*)?\]", RegexOptions.IgnoreCase)]
    private static partial Regex FormattingPattern();

    [GeneratedRegex(@"^(?:[\W\d_]|\b(?:dts|e?ac3|ddp?|aac|flac|hd|ma|truehd|atmos|[km]bps|khz)\b)+$")]
    private static partial Regex TechnicalPattern();

    /// <summary>An empty box with the word it belongs to.</summary>
    [GeneratedRegex(@"\[[ \-]*\]\s*\w*")]
    private static partial Regex EmptyBoxPattern();

    [GeneratedRegex(@"[\u2500-\u25FF]")]
    private static partial Regex DrawingPattern();

    [GeneratedRegex(@"^[^\p{L}\p{N}#\[]+")]
    private static partial Regex LeadingDecorationPattern();

    /// <summary>"The source release's own NFO:", which often lists tracks that this release does not have.</summary>
    [GeneratedRegex(@"(?<!read\W?)\bnfo:$")]
    private static partial Regex QuotedNfoPattern();

    /// <summary>"label....: value", "label.....value", "label----> value", "label : value", "label > value" and "label_______".</summary>
    [GeneratedRegex(@"^(?<label>.{1,40}?)(?:\s*(?:[._]{3,}|-{3,}>?|:)|\s+[<>]\s)[\s._:]*(?<value>.*)$")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"^(?:#\d+\s*)?(?:(?<audio>audios?|hang(?:ok|sav(?:ok)?)?)|sub(?:s|titles?)?|felirat(?:ok)?|text|szoveg)\d*\b(?<qualifier>.*)$")]
    private static partial Regex HeadingPattern();

    /// <summary>"Audio source: Hungarian BD" is not about tracks.</summary>
    [GeneratedRegex("source|forras")]
    private static partial Regex SourcePattern();

    /// <summary>An unlabelled heading has nothing more than "information" or numbers: "AUDIO 1    AUDIO 2".</summary>
    [GeneratedRegex(@"(?!info(?:rmation|rmacio)?\b|audio\d*\b)\b\p{L}+")]
    private static partial Regex ProsePattern();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex ColumnPattern();

    [GeneratedRegex("comment|kommentar|nincs")]
    private static partial Regex NotATrackPattern();

    [GeneratedRegex("forced|kiegeszito|kenyszer|signs|foreign|idegen")]
    private static partial Regex ForcedPattern();

    [GeneratedRegex(@"full|teljes|sdh|[+&]\s*(?:forced|kiegeszito|kenyszer)")]
    private static partial Regex FullPattern();

    [GeneratedRegex(@"^([a-z]+)\W+(?:e?-?ac-?3|ddp?|dts|truehd|aac|flac|l?pcm|opus|mp3)\b.*\d\s*kb")]
    private static partial Regex AudioTrackPattern();

    /// <summary>Without accents, like all lines.</summary>
    [GeneratedRegex(@"^([a-z]+) (?:feliratot|(?<audio>hangot|hangsavot|szinkront)) is tartalmaz\b")]
    private static partial Regex ContainsPattern();

    [GeneratedRegex(@"\b(\d{3,4})\s?[x×]\s?(\d{3,4})\b")]
    private static partial Regex ResolutionPattern();
}
