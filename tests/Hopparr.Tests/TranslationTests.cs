using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hopparr.Server.Alerts;
using Xunit;

namespace Hopparr.Tests;

/// <summary>The files in translations/. English is complete: the web scripts do not compile without a text they use.</summary>
public sealed class TranslationTests
{
    public static TheoryData<string> Languages => new(AlertText.Languages.Where(language => language != "en"));

    [Theory]
    [MemberData(nameof(Languages))]
    public void Has_the_same_texts_and_placeholders_as_English(string language)
    {
        var english = Read("en");
        var translated = Read(language);

        Assert.Equal(english.Keys.Order(), translated.Keys.Order());
        Assert.All(english, text => Assert.Equal(Placeholders(text.Value), Placeholders(translated[text.Key])));
    }

    [Fact]
    public void Every_failure_has_its_Discord_message()
    {
        var english = Read("en");
        Assert.All(Enum.GetNames<FailureReason>(), reason => Assert.Contains($"$.discord.failed{reason}", english));
    }

    private static string[] Placeholders(string text) => Regex.Matches(text, @"\{\w+\}").Select(m => m.Value).Order().ToArray();

    /// <summary>Texts by their path in the file.</summary>
    private static Dictionary<string, string> Read(string language, [CallerFilePath] string thisFile = "")
    {
        var file = Path.Combine(Path.GetDirectoryName(thisFile)!, "../../translations", $"{language}.json");
        return Flatten(JsonNode.Parse(File.ReadAllText(file))!).ToDictionary(text => text.GetPath(), text => text.GetValue<string>());
    }

    private static IEnumerable<JsonValue> Flatten(JsonNode node) =>
        node is JsonObject group ? group.SelectMany(member => Flatten(member.Value!)) : [node.AsValue()];
}
