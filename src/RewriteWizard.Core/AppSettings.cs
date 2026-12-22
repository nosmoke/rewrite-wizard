using System.Text.Json;
using System.Text.Json.Serialization;

namespace RewriteWizard.Core;

public enum ConnectionKind { ApiKey, ClaudeCode }

public enum ThemeChoice { SameAsWindows, Light, Dark }

public enum UpdateMode { AskDaily, Manual }

public sealed class AppSettings
{
    public const string DefaultQuickModel = "claude-haiku-5-5";
    public const string DefaultStrongModel = "claude-opus-5-6";

    public bool SetupDone { get; set; }
    public ConnectionKind Connection { get; set; } = ConnectionKind.ApiKey;
    public string QuickModel { get; set; } = DefaultQuickModel;
    public string StrongModel { get; set; } = DefaultStrongModel;
    public string MenuShortcut { get; set; } = "Ctrl+Shift+Space";
    public string Language1 { get; set; } = "English";
    public string Language2 { get; set; } = "Hebrew";
    public bool KeepFormatting { get; set; } = true;
    public ThemeChoice Theme { get; set; } = ThemeChoice.SameAsWindows;
    public UpdateMode Updates { get; set; } = UpdateMode.AskDaily;
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string SkippedVersion { get; set; } = "";
    public List<WritingAction> Actions { get; set; } = DefaultActions.Create();

    public string ModelFor(WritingAction action) => action.Model == ModelChoice.Quick ? QuickModel : StrongModel;

    /// <summary>Fixes values that a hand-edited or older file can hold.</summary>
    public AppSettings Normalize()
    {
        if (string.IsNullOrWhiteSpace(QuickModel)) QuickModel = DefaultQuickModel;
        if (string.IsNullOrWhiteSpace(StrongModel)) StrongModel = DefaultStrongModel;
        if (string.IsNullOrWhiteSpace(Language1)) Language1 = "English";
        if (string.IsNullOrWhiteSpace(Language2)) Language2 = "Hebrew";
        MenuShortcut ??= "";
        SkippedVersion ??= "";
        Actions ??= DefaultActions.Create();
        Actions.RemoveAll(a => a is null || string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Instruction));
        foreach (var action in Actions)
        {
            action.Shortcut ??= "";
            if (string.IsNullOrWhiteSpace(action.Id)) action.Id = Guid.NewGuid().ToString("N");
        }
        return this;
    }
}

public sealed class SettingsStore(string folder)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string FilePath { get; } = Path.Combine(folder, "settings.json");

    public AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings();
        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new()).Normalize();
        }
        catch (JsonException)
        {
            // Keep the unreadable file, so that custom actions in it can be recovered by hand.
            File.Copy(FilePath, FilePath + ".broken", overwrite: true);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
        File.Move(temp, FilePath, overwrite: true);
    }

    public static AppSettings Copy(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, Json), Json)!;
}
