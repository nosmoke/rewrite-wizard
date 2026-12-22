using System.Text;

namespace RewriteWizard.Core;

public static class TextTools
{
    /// <summary>True when the first letter with a direction is right-to-left, as in Hebrew or Arabic.</summary>
    public static bool IsRightToLeft(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF) return true;
            if (Rune.IsLetter(rune)) return false;
        }
        return false;
    }

    /// <summary>Gives the result the same outer spaces and line endings as the text it replaces.</summary>
    public static string FitToOriginal(string original, string result)
    {
        var body = result.Trim().ReplaceLineEndings("\n");
        if (body.Length == 0) return original;
        if (string.IsNullOrWhiteSpace(original)) return body.ReplaceLineEndings("\r\n");
        var start = original[..(original.Length - original.TrimStart().Length)];
        var end = original[original.TrimEnd().Length..];
        var newline = original.Contains('\n') && !original.Contains("\r\n") ? "\n" : "\r\n";
        return start + body.ReplaceLineEndings(newline) + end;
    }
}
