using System.Globalization;
using System.Text.Json;

namespace RewriteWizard.Core;

/// <summary>The app's own texts. They are written in English in the code, and Hebrew.json holds the Hebrew for each one.</summary>
public static class Texts
{
    private static readonly Lazy<Dictionary<string, string>> Hebrew = new(() =>
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream("Hebrew.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });

    public static bool IsHebrew { get; private set; }

    public static void Use(LanguageChoice choice) => IsHebrew = MeansHebrew(choice, CultureInfo.CurrentUICulture);

    public static bool MeansHebrew(LanguageChoice choice, CultureInfo windows) =>
        choice == LanguageChoice.Hebrew || (choice == LanguageChoice.SameAsWindows && windows.TwoLetterISOLanguageName == "he");

    /// <summary>The text in the app's language. Placeholders such as {0} stand for the values.</summary>
    public static string Tr(string english, params object[] values)
    {
        var text = Translate(IsHebrew, english);
        return values.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, values);
    }

    public static string Translate(bool hebrew, string english) => hebrew && Hebrew.Value.TryGetValue(english, out var text) ? text : english;

    /// <summary>Every English text that has a translation.</summary>
    public static IReadOnlyDictionary<string, string> AllHebrew => Hebrew.Value;
}
