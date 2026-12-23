using System.Text.Json;
using System.Text.Json.Serialization;

namespace RewriteWizard.Core;

/// <summary>ApiKey and ClaudeCode reach Claude. The other two reach ChatGPT.</summary>
public enum ConnectionKind { ApiKey, ClaudeCode, ChatGptPlan, OpenAiKey }

public enum ThemeChoice { SameAsWindows, Light, Dark }

/// <summary>The language of the app itself.</summary>
public enum LanguageChoice { SameAsWindows, English, Hebrew }

public enum UpdateMode { AskDaily, Manual }

public sealed class AppSettings
{
    public const string DefaultQuickModel = "claude-haiku-5-5";
    public const string DefaultStrongModel = "claude-opus-5-6";
    public const string DefaultOpenAiQuickModel = "gpt-6-luna";
    public const string DefaultOpenAiStrongModel = "gpt-6.2-sol";

    public const string DefaultRepeatShortcut = "Ctrl+Shift+4";
    public const string DefaultAllTextShortcut = "Ctrl+Shift+5";

    public bool SetupDone { get; set; }
    public ConnectionKind Connection { get; set; } = ConnectionKind.ApiKey;
    public string QuickModel { get; set; } = DefaultQuickModel;
    public string StrongModel { get; set; } = DefaultStrongModel;
    public string OpenAiQuickModel { get; set; } = DefaultOpenAiQuickModel;
    public string OpenAiStrongModel { get; set; } = DefaultOpenAiStrongModel;
    /// <summary>Empty means automatic: the app picks from the models that the ChatGPT plan offers.</summary>
    public string ChatGptQuickModel { get; set; } = "";
    public string ChatGptStrongModel { get; set; } = "";
    public string MenuShortcut { get; set; } = "Ctrl+Shift+Space";
    /// <summary>Runs the last action again. Null in files from before 0.6.0.</summary>
    public string? RepeatShortcut { get; set; }
    /// <summary>Selects all the text first, then runs an action on it. Null in files from before 0.6.0.</summary>
    public string? AllTextShortcut { get; set; }
    /// <summary>The Id of the action for <see cref="AllTextShortcut"/>. Empty opens the menu.</summary>
    public string? AllTextAction { get; set; }
    public LanguageChoice AppLanguage { get; set; } = LanguageChoice.SameAsWindows;
    public string Language1 { get; set; } = "English";
    public string Language2 { get; set; } = "Hebrew";
    /// <summary>Texts by the user, to copy the tone from.</summary>
    public string StyleSamples { get; set; } = "";
    public string WordsToUse { get; set; } = "";
    public string WordsToAvoid { get; set; } = "";
    public bool ShowChanges { get; set; } = true;
    public bool KeepFormatting { get; set; } = true;
    /// <summary>Checks text in the apps of <see cref="SuggestIn"/> while the user writes. Only ever turned on by the user.</summary>
    public bool Suggestions { get; set; }
    public List<string> SuggestIn { get; set; } = ["chrome", "msedge", "notepad"];
    /// <summary>Where the user dragged the suggestions icon to, by the name of the program.</summary>
    public Dictionary<string, IconPlace> IconPlaces { get; set; } = [];
    /// <summary>Shows a notice after an action that replaces text straight away.</summary>
    public bool ShowFixes { get; set; } = true;
    /// <summary>Ctrl + right-click opens the menu.</summary>
    public bool MouseMenu { get; set; } = true;
    public ThemeChoice Theme { get; set; } = ThemeChoice.SameAsWindows;
    public UpdateMode Updates { get; set; } = UpdateMode.AskDaily;
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string SkippedVersion { get; set; } = "";
    /// <summary>Which built-in actions this file has been offered, so that a deleted one does not return.</summary>
    public int ActionsVersion { get; set; }
    public List<WritingAction> Actions { get; set; } = DefaultActions.Create();

    /// <summary>The name to show for whoever answers.</summary>
    [JsonIgnore] public string AssistantName => NameFor(Connection);

    public static string NameFor(ConnectionKind connection) => connection is ConnectionKind.ApiKey or ConnectionKind.ClaudeCode ? "Claude" : "ChatGPT";

    public string ModelFor(WritingAction action)
    {
        var (quick, strong) = ModelsFor(Connection);
        return action.Model == ModelChoice.Quick ? quick : strong;
    }

    public (string Quick, string Strong) ModelsFor(ConnectionKind connection) => connection switch
    {
        ConnectionKind.ChatGptPlan => (ChatGptQuickModel, ChatGptStrongModel),
        ConnectionKind.OpenAiKey => (OpenAiQuickModel, OpenAiStrongModel),
        _ => (QuickModel, StrongModel),
    };

    public void ChooseModels(ConnectionKind connection, string quick, string strong)
    {
        switch (connection)
        {
            case ConnectionKind.ChatGptPlan: (ChatGptQuickModel, ChatGptStrongModel) = (quick, strong); break;
            case ConnectionKind.OpenAiKey: (OpenAiQuickModel, OpenAiStrongModel) = (quick, strong); break;
            default: (QuickModel, StrongModel) = (quick, strong); break;
        }
    }

    /// <summary>Fixes values that a hand-edited or older file can hold.</summary>
    public AppSettings Normalize()
    {
        if (string.IsNullOrWhiteSpace(QuickModel)) QuickModel = DefaultQuickModel;
        if (string.IsNullOrWhiteSpace(StrongModel)) StrongModel = DefaultStrongModel;
        if (string.IsNullOrWhiteSpace(OpenAiQuickModel)) OpenAiQuickModel = DefaultOpenAiQuickModel;
        if (string.IsNullOrWhiteSpace(OpenAiStrongModel)) OpenAiStrongModel = DefaultOpenAiStrongModel;
        ChatGptQuickModel ??= "";
        ChatGptStrongModel ??= "";
        if (string.IsNullOrWhiteSpace(Language1)) Language1 = "English";
        if (string.IsNullOrWhiteSpace(Language2)) Language2 = "Hebrew";
        StyleSamples ??= "";
        WordsToUse ??= "";
        WordsToAvoid ??= "";
        MenuShortcut ??= "";
        SkippedVersion ??= "";
        SuggestIn ??= [];
        IconPlaces = (IconPlaces ?? []).Where(p => p.Value is not null).ToDictionary();
        Actions ??= DefaultActions.Create();
        Actions.RemoveAll(a => a is null || string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Instruction));
        foreach (var action in Actions)
        {
            action.Shortcut ??= "";
            action.MyStyle ??= DefaultActions.UsesStyle(action.Id ?? "");
            if (string.IsNullOrWhiteSpace(action.Id)) action.Id = Guid.NewGuid().ToString("N");
        }
        if (ActionsVersion < 1 && Actions.All(a => a.Id != DefaultActions.ReplyId))
        {
            var reply = DefaultActions.Create().Single(a => a.Id == DefaultActions.ReplyId);
            reply.MyStyle = true;
            Actions.Add(reply);
        }
        // The settings file holds a copy of every instruction. One that the user wrote or changed stays.
        if (ActionsVersion < 2 && Actions.Find(a => a.Id == DefaultActions.ProofreadId && a.Instruction == DefaultActions.OldProofread) is { } proofread)
            proofread.Instruction = DefaultActions.Create().Single(a => a.Id == DefaultActions.ProofreadId).Instruction;
        ActionsVersion = 2;
        RepeatShortcut ??= UnlessTaken(DefaultRepeatShortcut, AllTextShortcut);
        AllTextShortcut ??= UnlessTaken(DefaultAllTextShortcut, RepeatShortcut);
        AllTextAction ??= DefaultActions.ProofreadId;
        if (Actions.All(a => a.Id != AllTextAction)) AllTextAction = "";
        return this;

        // A new shortcut starts out empty when the user already gave the usual one to something else.
        string UnlessTaken(string usual, string? other) =>
            Shortcut.FindDuplicates([("", usual), ("", MenuShortcut), ("", other ?? ""), .. Actions.Select(a => ("", a.Shortcut))])
                .Any(d => d.StartsWith(usual + ":")) ? "" : usual;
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
        if (!File.Exists(FilePath)) return new AppSettings().Normalize();
        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new()).Normalize();
        }
        catch (JsonException)
        {
            // Keep the unreadable file, so that custom actions in it can be recovered by hand.
            File.Copy(FilePath, FilePath + ".broken", overwrite: true);
            return new AppSettings().Normalize();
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
