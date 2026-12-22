using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Xunit;

namespace Hopparr.Tests.NCore;

/// <summary>Real nCore pages. They may not be republished, so they exist only on the developer's machine.</summary>
internal static class Fixtures
{
    public static readonly string? Folder = Find();

    public static IDocument Page(string name) =>
        new HtmlParser().ParseDocument(File.ReadAllText(Path.Combine(Folder!, name + ".html")));

    private static string? Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var fixtures = Path.Combine(folder.FullName, ".private", "fixtures");
            if (Directory.Exists(fixtures))
                return fixtures;
        }
        return null;
    }
}

internal sealed class FixtureFactAttribute : FactAttribute
{
    public FixtureFactAttribute() => Skip = Fixtures.Folder is null ? "no .private/fixtures" : null;
}

internal sealed class FixtureTheoryAttribute : TheoryAttribute
{
    public FixtureTheoryAttribute() => Skip = Fixtures.Folder is null ? "no .private/fixtures" : null;
}
