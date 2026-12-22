using System.Globalization;
using System.Text;

namespace Hopparr.Server.Sites.NCore;

internal static class TextFolding
{
    /// <summary>Lower case without accents, because uploaders write "magyar szöveg" and "MAGYAR SZOVEG" alike.</summary>
    public static string Fold(this string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                folded.Append(char.ToLowerInvariant(c));
        }
        return folded.ToString();
    }
}
