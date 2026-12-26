using Hopparr.Server.Sites.NCore;
using Xunit;

namespace Hopparr.Tests.NCore;

public class TechInfoParserTests
{
    [Fact]
    public void English_media_info()
    {
        AssertTracks("en hu", "en", 1920, 804, """
            General
            Complete name                            : The.Hungarian.Lighthouse.mkv
            Title                                    : German Lighthouse

            Video
            Format                                   : HEVC
            Width                                    : 1 920 pixels
            Height                                   : 804 pixels
            Language                                 : Japanese

            Audio #1
            Format                                   : E-AC-3
            Language                                 : Hungarian
            Forced                                   : No

            Audio #2
            Format                                   : DTS
            Title                                    : Surround 5.1
            Language                                 : English (US)

            Audio #3
            Format                                   : AAC LC
            Title                                    : Commentary by the director
            Language                                 : French

            Text #1
            Title                                    : Forced
            Language                                 : Hungarian
            Forced                                   : No

            Text #2
            Language                                 : German
            Forced                                   : Yes

            Text #3
            Title                                    : SDH
            Language                                 : English
            Forced                                   : No

            Menu
            00:00:00.000                             : en:Chapter 01
            """);
    }

    [Fact]
    public void Arrows_after_labels() => AssertTracks("en fr hu", "en hu", null, null, """
        AUDiO-------------->  ENGLiSH DTS-HD MA 5.1, FRENCH DTS 5.1,
                              HUNGARiAN DD 2.0, GERMAN DD 2.0 COMMENTARY
        SUBTiTLE----------->  ENGLiSH, HUNGARiAN
        EXTRA-------------->  https://example.com  - Az extrakhoz NINCS magyar felirat!!
        """);

    [Fact]
    public void Two_columns_of_tracks() => AssertTracks("en hu", "hu", null, null, """
        │ AUDIO1 INFORMATION ░▒▓█■─────────┐ AUDIO2 INFORMATION ░▒▓█■─────────┐ │
        │ Format.........: 2.0 /AC3/       │ Format.........: 5.1 /DTS/       │ │
        │ Language.......: magyar/regi sz./│ Language.......: magyar /uj sz./ │ │
        │ AUDIO3 INFORMATION ░▒▓█■─────────┐ AUDIO4 INFORMATION ░▒▓█■─────────┐ │
        │ Language.......: angol           │ Language.......: nemet kommentar │ │
        │ SUBTITLES......: magyar                                               │
        """);

    [Fact]
    public void Numbered_tracks_that_say_whether_they_are_in_the_file() => AssertTracks("en hu", "en hu", null, null, """
        AUDiO iNFORMATiON

        AUDiO: #1(int)Eng DDPlus         5.1               1024kb/s *
               #2(int)Hun DD             5.1                640kb/s

        SUBS........: (ext) Hun full+forced, (ext) Eng full
        """);

    [Fact]
    public void Format_before_the_language() => AssertTracks("en hu ja", "hu ja", null, null, """
        Audios........: DTS-HD Master Audio     angol 3693 kbps 5.1
                        Dolby Digital           magyar 640 kbps 5.1 /default/
                        DDP-Atmos               jap  768 kbps
        Subtitles.....: magyar, magyar forced /.srt/, jap
        """);

    [Fact]
    public void Forum_formatting() => AssertTracks("en", "en es", null, null, """
        [color=#3774F6][b]Audio Info[/b][/color]
        Codec................: DTS
        Language.............: English
        [color=#3774F6][b]Subtitle Info[/b][/color]
        English (SDH) | Spanish (Castilian)
        """);

    [Fact]
    public void Tables_with_tick_boxes()
    {
        AssertTracks("en hu", "hu sl", null, null, """
            Audio iNfo
                                    DTS            5.1            2.0
                 [■] Hungarian        [ ]      kbps  [■] 384 kbps   [ ]      kbps
                 [ ] Polish           [ ]      kbps  [ ]     kbps   [ ]
                 [■] English          [ ]      kbps  [■] 448 kbps   [ ]

            Subtitles iNfo
                 [ ] Greek     [■] Hungarian
                 [ ] Swedish   [ ] Norwegian
                 [ ] Slovak    [■] Slovenian
            """);
        AssertTracks("", "hu", null, null, """
            ┌Feliratok:───────────────────────────┐
            │  Magyar.....................:   [█] │
            │  Angol......................:   [ ] │
            │  Nemet Forced...............:   [█] │
            """);
    }

    [Fact]
    public void Hungarian_media_info_names_a_track_by_title_when_it_has_no_language()
    {
        AssertTracks("en", "hu", 720, 304, """
            Kép
            Szélesség                                : 720 képpont
            Magasság                                 : 304 képpont
            Nyelv                                    : német

            Hang
            Formátum                                 : AC-3
            Cím                                      : German dub
            Nyelv                                    : angol

            Szöveg #1
            Formátum                                 : UTF-8
            Cím                                      : magyar
            Forced                                   : nem

            Szöveg #2
            Cím                                      : French Connection fansub
            """);
    }

    [Fact]
    public void Bd_info()
    {
        AssertTracks("en hu", "hu", 1920, 1080, """
            VIDEO:

            Codec                   Bitrate             Description
            ---------------         -------------       -----------
            MPEG-4 AVC Video        30,000 kbps         1080p / 24 fps / 16:9 / High Profile 4.1

            AUDIO:

            Codec                           Language        Bitrate         Description
            ---------------                 -------------   -------------   -----------
            DTS-HD Master Audio             English         3000 kbps       5.1 / 48 kHz / 24-bit (DTS Core: 5.1 / 48 kHz)
            Dolby Digital Audio             Hungarian       640 kbps        5.1 / 48 kHz

            SUBTITLES:

            Codec                           Language        Bitrate         Description
            ---------------                 -------------   -------------   -----------
            Presentation Graphics           Hungarian       20.10 kbps      1920x1080 / 900 Captions
            """);
    }

    [Fact]
    public void Scene_labels_with_continuation_lines()
    {
        AssertTracks("en hu", "en hu", 1280, 536, """
            ██   HUN.TiTLE.....: Magyar vilagitotorony
            ██   RESOLUTiON....: 1280x536
            ██   AUDiO.........: Hungarian   DDP            5.1  @   384 kbps  / #1 /
            ██                   English     TrueHD.Atmos   5.1  @  3000 kbps
            ██   SUBTiTLES.....: Hungarian + Forced / #1 / (SRT)
            ██                   German forced (SRT)
            ██                   English + SDH (SRT)
            ██   AUDiO.SOURCE..: German BD
            ██   NOTES.........: French, Italian hang torolve
            ██                   Spanish, Polish is
            """);
    }

    [Fact]
    public void Scene_headings_with_language_columns()
    {
        AssertTracks("en hu", "en", null, null, """
            ▓█  │  AUDiO                               │  █▓
            ▓█  │                                      │  █▓
            ▓█  │  LANGUAGE ...: Hungarian │ English   │  █▓
            ▓█  │  CODEC ......: AC3       │ AC3       │  █▓
            ▓█  │  SUBTiTLES                           │  █▓
            ▓█  │  LANGUAGE ...: Hungarian │ English   │  █▓
            ▓█  │  TYPE .......: Forced    │ Full + SDH│  █▓
            """);
    }

    [Fact]
    public void Numbered_tracks_with_the_language_in_the_label()
    {
        AssertTracks("hu ko", "en", null, null, """
            #01 AUDIO..............HUN DD 5.1
                                   @ 640 kbps
            #02 AUDIO..............KOR DD 5.1
            #03 SUB.HUN................FORCED
            #04 SUB.ENG................SUBRIP

            Ez a valtozat a magyar, nemet Blu-ray lemezrol
            """);
    }

    [Fact]
    public void Only_ticked_boxes_count()
    {
        AssertTracks("en hu", "", 720, 576, """
            Resolution.......: 720 x 576
            AUDIO______________________
            [■] English      [x] Dolby Digital 5.1   [ 384 ] Kbps
            [x] Hungarian    [ ] German
            [ ] Czech        [ ] Dolby Digital 5.1   [ 000 ] Kbps

            Subtitle    :  HUN  Full[-]  Forced[-]
            """);
    }

    [Fact]
    public void An_audio_track_line_after_the_subtitles_is_audio()
    {
        AssertTracks("en", "hu", null, null, """
            Felirat(ok).......: Magyar teljes

            Angol AC3 5.1 448 Kbit 48 kHz
            """);
    }

    [Theory]
    [InlineData("Hungarian", "hu")]
    [InlineData("Hungarian + Forced", "hu")]
    [InlineData("Hungarian Forced & Full", "hu")]
    [InlineData("magyar teljes és kiegészítő", "hu")]
    [InlineData("English,Hungarian,Hungarian forced", "en hu")]
    [InlineData("Hun Forced + Full (SRT), 2xEng Full (SRT)", "en hu")]
    [InlineData("hun,forced,full,eng,forced", "hu")]
    [InlineData("Hungarian forced, English", "en")]
    [InlineData("Hungarian forced, full English", "en")]
    [InlineData("Forced Hungarian, Traditional Chinese", "zh")]
    [InlineData("Forced: Hungarian, Full: English", "en")]
    [InlineData("Hungarian (signs & songs), English", "en")]
    [InlineData("magyar, csak az idegen nyelvu reszekhez", "")]
    [InlineData("Italian (Hungarian fansub)", "it")]
    [InlineData("English\nLanguage.....: Hungarian", "en")]
    [InlineData("English, magyar kiegészítő", "en")]
    [InlineData("English, Hungarian   (SRT)   Forced", "en")]
    public void Forced_only_subtitles_do_not_count(string value, string expected) =>
        AssertTracks("", expected, null, null, $"SUBTiTLES....: {value}");

    [Theory]
    [InlineData("AUDIO1.......: DDP5.1 448 kb/s Hungarian\nAUDIO2.......: DTS-HD MA 7.1 English")]
    [InlineData("Audio: [AAC] HuN 2.0 @ 128kbps\n       en AAC 2.0 96 kb/s")]
    [InlineData("|  AUDIO     > Hungarian 96kb/s 2ch AAC, English  |")]
    [InlineData("Audio: English Hungarian")]
    public void Audio_languages_after_technical_words_or_each_other(string text) => AssertTracks("en hu", "", null, null, text);

    [Fact]
    public void Long_repetitive_lines_do_not_hang() =>
        AssertTracks("", "", null, null, "Audio: " + string.Concat(Enumerable.Repeat("1x ", 500)));

    [Fact]
    public void Tracks_of_a_quoted_source_nfo_do_not_count()
    {
        AssertTracks("hu", "en", 1280, 720, """
            Audio:       HUN 2.0 192kbps
            Subtitles:   ENG

            MADEUP nfo:

               RESOLUTiON....: 1280x720
               AUDiO.........: German DTS 5.1 1536 kbps
               SUBTiTLES.....: English, Hungarian
            """);
    }

    [Fact]
    public void A_type_below_the_languages_tells_which_are_forced_only()
    {
        AssertTracks("", "en", null, null, """
            SUBTiTLES....: Hungarian │ English
            FORMAT.......: srt       │ srt
            TYPE.........: Forced    │ Full
            """);
        AssertTracks("", "", null, null, "Subtitle: Hungarian\nForced: Yes");
    }

    [Theory]
    [InlineData("Menü: nincs\nFelirat(ok): angol\nHangsáv: magyar 2.0 , magyar audiokommentár\nExtra: nincs", "hu", "en")]
    [InlineData("Hangsáv: Angol 2.0\nFeliratok: Magyar, Magyar (SDH), Angol (Forced), Angol, Angol (SDH)", "en", "en hu")]
    [InlineData("Hangsáv: Japán 2.0\nFeliratok: Angol, Portugál (brazil), Spanyol, Spanyol (latin-amerikai)", "ja", "en es pt")]
    [InlineData("Egy jó film.\nMagyar feliratot is tartalmaz.", "", "hu")]
    [InlineData("Nem tartalmaz magyar feliratot.", "", "")]
    [InlineData("A magyar származású tudós hangja.\nFelirat készül.", "", "")]
    public void Descriptions(string text, string audio, string subtitles) => AssertTracks(audio, subtitles, null, null, text);

    [Theory]
    [InlineData("Magyar Blu-ray lemezrol szarmazik, magyar felirattal.")]
    [InlineData("SUBTITLES: None\n\nHungarian, English will follow")]
    [InlineData("Felirat: nincs magyar")]
    [InlineData("Forced subtitles: Hungarian")]
    [InlineData("Subtitles (forced): Hungarian")]
    [InlineData("Audio commentary: Hungarian")]
    [InlineData("Audio source: Hungarian DVD")]
    [InlineData("AUDIO\nFormat: AC3\nNOTES\nLanguage: Hungarian")]
    [InlineData("Subtitles are Hungarian")]
    [InlineData("Audio: DTS 5.1 from the Hungarian disc")]
    [InlineData("Subtitles: 2, see the Hungarian forum")]
    [InlineData("Subtitles: English2Hungarian")]
    public void Unsupported_languages_are_left_out(string text) => AssertTracks("", "", null, null, text);

    private static void AssertTracks(string audio, string subtitles, int? width, int? height, string text)
    {
        var info = TechInfoParser.Parse(text);

        Assert.Equal(audio, string.Join(' ', info.AudioLanguages.Order()));
        Assert.Equal(subtitles, string.Join(' ', info.SubtitleLanguages.Order()));
        Assert.Equal((width, height), (info.VideoWidth, info.VideoHeight));
    }
}
