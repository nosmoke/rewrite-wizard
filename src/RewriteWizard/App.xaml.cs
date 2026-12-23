using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RewriteWizard.Core;
using RewriteWizard.Core.OpenAi;
using RewriteWizard.Native;
using RewriteWizard.Services;
using RewriteWizard.Windows;
using Velopack;

namespace RewriteWizard;

public partial class App : Application
{
    // Not in the install folder, which is replaced by updates.
    private static readonly string DataFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rewrite Wizard");

    /// <summary>One for the whole app, because only one renewal of the sign-in may run at a time.</summary>
    internal static ChatGptSession ChatGpt => field ??= new(new ChatGptStore(DataFolder), OpenAiServer);

    // The desktop tests stand in for OpenAI. Only an address on this computer is accepted.
    private static OpenAiEndpoints? OpenAiServer =>
        Environment.GetEnvironmentVariable("REWRITE_WIZARD_TEST_SERVER") is { Length: > 0 } address ? OpenAiEndpoints.ForTests(address) : null;

    private readonly SettingsStore _store = new(DataFolder);
    private readonly UpdateService _updates = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private HwndSource _messages = null!;
    private HotkeyService _hotkeys = null!;
    private MouseService _mouse = null!;
    private SuggestionService _suggestions = null!;
    private SuggestionIcon? _suggestionIcon;
    private TrayIcon _tray = null!;
    private MenuWindow? _menu;
    private SettingsWindow? _settingsWindow;
    private CancellationTokenSource? _job;
    private bool _capturing;
    /// <summary>For repeating it. Only kept until the app closes, because a request can hold the user's own words.</summary>
    private WritingAction? _lastAction;
    /// <summary>What was last replaced, to look at or undo. Only kept until the app closes.</summary>
    private LastChange? _lastChange;
    private DoneWindow? _done;
    private ResultWindow? _lastWindow;

    private sealed record LastChange(string Name, string Original, string OriginalText, Answer Result, nint Window, KeyWatch Keys);

    internal static nint MessageWindow { get; set; }
    internal AppSettings Settings { get; private set; } = new();

    [STAThread]
    public static void Main(string[] args)
    {
        // Must come first: the installer and updater start the app with special arguments.
        VelopackApp.Build().OnAfterInstallFastCallback(_ => ShellIcons.Refresh()).OnAfterUpdateFastCallback(_ => ShellIcons.Refresh()).OnBeforeUninstallFastCallback(_ =>
        {
            Autostart.Enabled = false;
            KeyVault.Delete(KeyVault.Claude);
            KeyVault.Delete(KeyVault.OpenAi);
            new ChatGptStore(DataFolder).Delete();
        }).Run();

        using var single = new Mutex(true, @"Local\RewriteWizard", out var first);
        using var open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\RewriteWizard.Open");
        if (!first)
        {
            open.Set();
            return;
        }
        var app = new App();
        app.InitializeComponent();
        ThreadPool.RegisterWaitForSingleObject(open, (_, _) => app.Dispatcher.BeginInvoke(app.ShowSettings), null, -1, false);
        app.Startup += (_, _) => app.Begin(background: args.Contains("--background"));
        app.Run();
    }

    private void Begin(bool background)
    {
        DispatcherUnhandledException += (_, e) =>
        {
            LogError(e.Exception);
            _tray?.Notify(Tr("Something went wrong"), e.Exception.Message);
            e.Handled = true;
        };
        Settings = _store.Load();
        UseLanguage();
        ThemeService.Use(Settings.Theme);
        _messages = new HwndSource(new HwndSourceParameters("RewriteWizard") { ParentWindow = -3, WindowStyle = 0 });
        MessageWindow = _messages.Handle;
        _hotkeys = new HotkeyService(_messages);
        _mouse = new MouseService(() => Dispatcher.BeginInvoke(() => _ = OpenMenuAsync()));
        _suggestions = new SuggestionService((request, cancel) => CreateClient(Settings).CompleteAsync(request, null, cancel), (text, open) => LiveCheck.Request(Settings, text, open));
        _suggestions.Changed += view => Dispatcher.BeginInvoke(() => ShowSuggestions(view));
        _tray = new TrayIcon(ShowSettings, () => _ = CheckFromTrayAsync(), () => ShowSettingsPage(SettingsWindow.WhatsNewPage), ShowLastChange, Quit);
        _tray.ShowMenu();
        ResumeHotkeys(announceRefused: true);
        _suggestions.Use(Settings.Suggestions, Settings.SuggestIn);

        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            var due = Settings.LastUpdateCheck is not { } last || DateTimeOffset.UtcNow - last > TimeSpan.FromHours(23);
            if (Settings.Updates == UpdateMode.AskDaily && due) await CheckForUpdatesAsync(asked: false);
        };
        _updateTimer.Start();

        if (!Settings.SetupDone) ShowSettings();
        else if (!background) _tray.Notify(Tr("Rewrite Wizard is running"), Tr("Select text anywhere and press {0}.", Settings.MenuShortcut));
    }

    private void Quit()
    {
        _job?.Cancel();
        _hotkeys.Dispose();
        _mouse.Dispose();
        _suggestions.Dispose();
        _tray.Dispose();
        _messages.Dispose();
        Shutdown();
    }

    private static void LogError(Exception error)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(Path.Combine(DataFolder, "last-error.txt"), $"{DateTimeOffset.Now:u} {UpdateService.CurrentVersion}\n{error}");
        }
        catch (IOException) { }
    }

    // ---- Shortcuts ----

    internal void SuspendHotkeys() => _hotkeys.Clear();

    internal void ResumeHotkeys(bool announceRefused = false)
    {
        var items = new List<(string, string, Action)> { (Tr("Menu"), Settings.MenuShortcut, () => _ = OpenMenuAsync()) };
        items.Add((Tr("Repeat the last action"), Settings.RepeatShortcut ?? "", () => _ = RepeatAsync()));
        items.Add((Tr("Use on all the text"), Settings.AllTextShortcut ?? "", () => _ = RunOnAllTextAsync()));
        items.AddRange(Settings.Actions.Where(a => a.Enabled)
            .Select(a => (a.Name, a.Shortcut, (Action)(() => _ = RunFromShortcutAsync(a)))));
        var refused = _hotkeys.Register(items);
        _mouse.Use(Settings.MouseMenu);
        if (announceRefused && refused.Count > 0)
            _tray.Notify(Tr("Some shortcuts are taken"), Tr("Another app uses: {0}. Choose others in Settings.", string.Join(", ", refused)));
    }

    private async Task<Selection?> CaptureAsync(bool all = false)
    {
        if (_capturing) return null;
        _capturing = true;
        try { return await SelectionService.CaptureAsync(all); }
        catch (InvalidOperationException e)
        {
            _tray.Notify(Tr("Could not read the selection"), e.Message);
            return null;
        }
        finally { _capturing = false; }
    }

    private async Task OpenMenuAsync(bool all = false)
    {
        if (_menu is not null)
        {
            _menu.Close();
            return;
        }
        if (await CaptureAsync(all) is not { } selection) return;
        _menu = new MenuWindow([.. Settings.Actions.Where(a => a.Enabled)], selection.Text, Settings.AssistantName);
        _menu.Closed += (_, _) => _menu = null;
        _menu.Chosen += action =>
        {
            WindowTools.BringToFront(selection.Window);
            _ = RunAsync(action, selection);
        };
        _menu.Show();
        WindowTools.BringToFront(new WindowInteropHelper(_menu).Handle);
        _menu.Activate();
    }

    private async Task RunFromShortcutAsync(WritingAction action)
    {
        if (await CaptureAsync() is { } selection) await RunAsync(action, selection);
    }

    private async Task RunOnAllTextAsync()
    {
        if (Settings.Actions.FirstOrDefault(a => a.Id == Settings.AllTextAction) is not { } action) await OpenMenuAsync(all: true);
        else if (await CaptureAsync(all: true) is { } selection) await RunAsync(action, selection);
    }

    private async Task RepeatAsync()
    {
        if (_lastAction is not { } last)
        {
            _tray.Notify(Tr("Nothing to repeat yet"), Tr("Use an action first. This shortcut then runs it again on any text you select."));
            return;
        }
        if (await CaptureAsync() is { } selection)
            await RunAsync(DefaultActions.Again(last, Settings.Actions, !string.IsNullOrWhiteSpace(selection.Text)), selection);
    }

    // ---- Actions ----

    internal static IAiClient CreateClient(AppSettings settings, string? key = null)
    {
        if (settings.Connection == ConnectionKind.ChatGptPlan)
            return ChatGpt.SignedIn ? new OpenAiClient(ChatGpt) : throw new AiException(Tr("Open Settings and choose Continue with ChatGPT first."));
        if (settings.Connection == ConnectionKind.ClaudeCode)
        {
            var path = ClaudeCodeClient.Find()
                ?? throw new AiException(Tr("Claude Code was not found on this PC. Install it, then try again."));
            return new ClaudeCodeClient(path, Path.Combine(Path.GetTempPath(), "RewriteWizard"));
        }
        var openAi = settings.Connection == ConnectionKind.OpenAiKey;
        key ??= KeyVault.Read(openAi ? KeyVault.OpenAi : KeyVault.Claude);
        if (string.IsNullOrWhiteSpace(key)) throw new AiException(Tr("Add your {0} API key in Settings first.", openAi ? "OpenAI" : "Claude"));
        return openAi ? new OpenAiClient(key.Trim(), OpenAiServer) : new ApiClaudeClient(key.Trim());
    }

    // An explanation or summary is only shown, so the original formatting has no place in it.
    private FormattedText? FormattingFor(WritingAction action, Selection selection) =>
        Settings.KeepFormatting && action.Output != OutputMode.Window ? selection.Formatted : null;

    private async Task<Answer> AskAsync(WritingAction action, Selection selection, FollowUp? followUp, IProgress<string>? progress, CancellationToken cancel)
    {
        var formatted = followUp is { Formatted: false } ? null : FormattingFor(action, selection);
        var request = PromptBuilder.Build(Settings, action, formatted?.Markup ?? selection.Text, formatted is not null, followUp);
        var reply = await CreateClient(Settings).CompleteAsync(request, progress, cancel);
        return formatted?.Apply(reply) ?? new Answer(TextTools.FitToOriginal(selection.Text, reply));
    }

    private async Task RunAsync(WritingAction action, Selection selection)
    {
        if (string.IsNullOrWhiteSpace(selection.Text) && action.Id != DefaultActions.AskId)
        {
            _tray.Notify(Tr("No text selected"), Tr("Select some text first. Apps that run as administrator can't be read."));
            return;
        }
        _lastAction = action;
        _job?.Cancel();
        var job = _job = new CancellationTokenSource();
        if (action.Output != OutputMode.Replace)
        {
            ShowResult(action, selection, ready: null, note: null);
            return;
        }

        var busy = new BusyWindow(action.Name, job.Cancel);
        busy.Show();
        try
        {
            var result = await AskAsync(action, selection, null, null, job.Token);
            busy.Close();
            _done?.Close();
            KeyWatch.Forget();
            if (await SelectionService.PasteAsync(selection.Window, result))
            {
                Remember(action, selection, result);
                if (Settings.ShowFixes) ShowDone();
            }
            else ShowResult(action, selection, result, Tr("You moved to another window, so nothing was replaced."));
        }
        catch (OperationCanceledException) { }
        catch (AiException e) { _tray.Notify(Tr("{0} did not work", action.Name), e.Link is null ? e.Message : e.Message + " " + Tr("Click here to manage usage."), e.Link); }
        catch (InvalidOperationException e) { _tray.Notify(Tr("{0} did not work", action.Name), e.Message); }
        finally
        {
            busy.Close();
            if (_job == job) _job = null;
        }
    }

    private void ShowResult(WritingAction action, Selection selection, Answer? ready, string? note)
    {
        var canReplace = action.Output != OutputMode.Window && selection.Text.Length > 0;
        var original = canReplace ? FormattingFor(action, selection)?.Original ?? selection.Text : null;
        var window = new ResultWindow(action.Name, original,
            (followUp, progress, cancel) => AskAsync(action, selection, followUp, progress, cancel), ready, note, Settings.ShowChanges);
        window.ShowChangesChosen += show =>
        {
            Settings.ShowChanges = show;
            _store.Save(Settings);
        };
        window.Accepted += async answer =>
        {
            window.Hide();
            WindowTools.BringToFront(selection.Window);
            var pasted = false;
            KeyWatch.Forget();
            try { pasted = await SelectionService.PasteAsync(selection.Window, answer.Html is null ? new(TextTools.FitToOriginal(selection.Text, answer.Text)) : answer); }
            catch (InvalidOperationException) { }
            if (pasted)
            {
                window.Close();
                Remember(action, selection, answer);
            }
            else window.ShowAgain(Tr("The original window could not be reached. Copy the text instead."));
        };
        window.Show();
        WindowTools.BringToFront(new WindowInteropHelper(window).Handle);
        window.Activate();
    }

    // ---- The last change ----

    private void Remember(WritingAction action, Selection selection, Answer result)
    {
        _lastChange?.Keys.Stop();
        // Text that was written without a selection replaced nothing.
        _lastChange = selection.Text.Length == 0 ? null
            : new(action.Name, FormattingFor(action, selection)?.Original ?? selection.Text, selection.Text, result, selection.Window, new KeyWatch(selection.Window));
    }

    private void ShowDone()
    {
        if (_lastChange is not { } change) return;
        var count = TextDiff.Count(change.Original, change.Result.Text);
        var text = count switch { 0 => Tr("Nothing to change"), 1 => Tr("1 change"), null => Tr("The text is replaced"), _ => Tr("{0} changes", count) };
        var done = _done = new DoneWindow($"{change.Name}: {text}", count == 0 ? null : ShowLastChange,
            count == 0 || !change.Keys.Untouched ? null : () => _ = UndoAsync(change));
        done.Closed += (_, _) =>
        {
            if (_done == done) _done = null;
        };
        // Once the user types on, the notice is in the way and its button would undo the wrong thing.
        change.Keys.Touched += done.Close;
        done.Show();
    }

    private void ShowLastChange()
    {
        if (_lastChange is not { } change)
        {
            _tray.Notify(Tr("No changes yet"), Tr("After an action replaces text, you can look at the change here."));
            return;
        }
        _lastWindow?.Close();
        var window = _lastWindow = new ResultWindow(change.Name, change.Original, change.OriginalText, change.Result,
            change.Keys.Untouched ? () => _ = UndoAsync(change) : null);
        window.Show();
        WindowTools.BringToFront(new WindowInteropHelper(window).Handle);
        window.Activate();
    }

    private async Task UndoAsync(LastChange change)
    {
        if (change.Keys.Untouched)
        {
            WindowTools.BringToFront(change.Window);
            if (await SelectionService.UndoAsync(change.Window))
            {
                change.Keys.Stop();
                return;
            }
        }
        _tray.Notify(Tr("Nothing was undone"), Tr("The text has changed since. Choose Last change next to the clock to copy the original."));
    }

    // ---- Settings and updates ----

    private void ShowSettings() => ShowSettingsPage(null);

    private void ShowSettingsPage(int? page)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(SettingsStore.Copy(Settings));
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                // Undoes a theme that was tried out and not saved.
                ThemeService.Use(Settings.Theme);
                ResumeHotkeys();
            };
            _settingsWindow.Show();
        }
        if (page is { } index) _settingsWindow.ShowPage(index);
        _settingsWindow.Activate();
    }

    internal void Apply(AppSettings settings)
    {
        settings.LastUpdateCheck = Settings.LastUpdateCheck;
        settings.SkippedVersion = Settings.SkippedVersion;
        settings.ShowChanges = Settings.ShowChanges;
        settings.SetupDone = true;
        // The icon can have been moved while the settings were open.
        settings.IconPlaces = Settings.IconPlaces;
        _store.Save(settings);
        Settings = settings;
        UseLanguage();
        _tray.ShowMenu();
        ResumeHotkeys(announceRefused: true);
        // Made again in the new language when it is needed.
        _suggestionIcon?.Close();
        _suggestionIcon = null;
        _suggestions.Use(Settings.Suggestions, Settings.SuggestIn);
    }

    private void ShowSuggestions(SuggestionView? view)
    {
        // One can still be on its way when the user turns this off.
        if (!Settings.Suggestions) view = null;
        if (view is null && _suggestionIcon is null) return;
        _suggestionIcon ??= new SuggestionIcon(_suggestions, () => ShowSettingsPage(SettingsWindow.SuggestionsPage), app => Settings.IconPlaces.GetValueOrDefault(app), KeepIconPlace);
        _suggestionIcon.Show(view);
    }

    /// <param name="place">Null puts the icon back in its usual corner.</param>
    private void KeepIconPlace(string app, IconPlace? place)
    {
        if (place is null) Settings.IconPlaces.Remove(app);
        else Settings.IconPlaces[app] = place;
        _store.Save(Settings);
    }

    private void UseLanguage()
    {
        Texts.Use(Settings.AppLanguage);
        DefaultActions.TranslateNames(Settings.Actions, Texts.IsHebrew);
    }

    private async Task CheckFromTrayAsync()
    {
        if (await CheckForUpdatesAsync(asked: true) is { } answer) _tray.Notify(Tr("Check for new versions"), answer);
    }

    /// <summary>Shows a new version on the What's new page. Returns what to tell the user when there is none.</summary>
    internal async Task<string?> CheckForUpdatesAsync(bool asked)
    {
        if (!_updates.CanUpdate) return Tr("This copy was not installed with the setup file, so it can't update itself.");
        try
        {
            var update = await _updates.CheckAsync();
            Settings.LastUpdateCheck = DateTimeOffset.UtcNow;
            _store.Save(Settings);
            if (update is null) return Tr("You have the newest version, {0}.", UpdateService.CurrentVersion);
            var version = update.TargetFullRelease.Version.ToString();
            if (!asked && version == Settings.SkippedVersion) return null;
            ShowSettingsPage(SettingsWindow.WhatsNewPage);
            _settingsWindow!.ShowUpdate(version, update.TargetFullRelease.NotesMarkdown ?? "", progress => _updates.InstallAsync(update, progress));
            return null;
        }
        catch (Exception e)
        {
            // The daily check stays quiet, for example when the PC is offline.
            LogError(e);
            return UpdateProblem.Explain(e);
        }
    }

    internal void SkipVersion(string version)
    {
        Settings.SkippedVersion = version;
        _store.Save(Settings);
    }
}
