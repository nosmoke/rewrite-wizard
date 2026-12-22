using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RewriteWizard.Core;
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

    private readonly SettingsStore _store = new(DataFolder);
    private readonly UpdateService _updates = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private HwndSource _messages = null!;
    private HotkeyService _hotkeys = null!;
    private TrayIcon _tray = null!;
    private MenuWindow? _menu;
    private SettingsWindow? _settingsWindow;
    private CancellationTokenSource? _job;
    private bool _capturing;

    internal static nint MessageWindow { get; set; }
    internal AppSettings Settings { get; private set; } = new();

    [STAThread]
    public static void Main(string[] args)
    {
        // Must come first: the installer and updater start the app with special arguments.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ =>
        {
            Autostart.Enabled = false;
            KeyVault.Delete();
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
            _tray?.Notify("Something went wrong", e.Exception.Message);
            e.Handled = true;
        };
        Settings = _store.Load();
        _messages = new HwndSource(new HwndSourceParameters("RewriteWizard") { ParentWindow = -3, WindowStyle = 0 });
        MessageWindow = _messages.Handle;
        _hotkeys = new HotkeyService(_messages);
        _tray = new TrayIcon(ShowSettings, () => _ = CheckForUpdatesAsync(asked: true), Quit);
        ResumeHotkeys(announceRefused: true);

        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            var due = Settings.LastUpdateCheck is not { } last || DateTimeOffset.UtcNow - last > TimeSpan.FromHours(23);
            if (Settings.Updates == UpdateMode.AskDaily && due) await CheckForUpdatesAsync(asked: false);
        };
        _updateTimer.Start();

        if (!Settings.SetupDone) ShowSettings();
        else if (!background) _tray.Notify("Rewrite Wizard is running", $"Select text anywhere and press {Settings.MenuShortcut}.");
    }

    private void Quit()
    {
        _job?.Cancel();
        _hotkeys.Dispose();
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
        var items = new List<(string, string, Action)> { ("Menu", Settings.MenuShortcut, () => _ = OpenMenuAsync()) };
        items.AddRange(Settings.Actions.Where(a => a.Enabled)
            .Select(a => (a.Name, a.Shortcut, (Action)(() => _ = RunFromShortcutAsync(a)))));
        var refused = _hotkeys.Register(items);
        if (announceRefused && refused.Count > 0)
            _tray.Notify("Some shortcuts are taken", $"Another app uses: {string.Join(", ", refused)}. Choose others in Settings.");
    }

    private async Task<Selection?> CaptureAsync()
    {
        if (_capturing) return null;
        _capturing = true;
        try { return await SelectionService.CaptureAsync(); }
        catch (InvalidOperationException e)
        {
            _tray.Notify("Could not read the selection", e.Message);
            return null;
        }
        finally { _capturing = false; }
    }

    private async Task OpenMenuAsync()
    {
        if (_menu is not null)
        {
            _menu.Close();
            return;
        }
        if (await CaptureAsync() is not { } selection) return;
        _menu = new MenuWindow([.. Settings.Actions.Where(a => a.Enabled)], selection.Text);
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

    // ---- Actions ----

    internal static IClaudeClient CreateClient(AppSettings settings, string? key = null)
    {
        if (settings.Connection == ConnectionKind.ClaudeCode)
        {
            var path = ClaudeCodeClient.Find()
                ?? throw new ClaudeException("Claude Code was not found on this PC. Install it, then try again.");
            return new ClaudeCodeClient(path, Path.Combine(Path.GetTempPath(), "RewriteWizard"));
        }
        key ??= KeyVault.Read();
        return string.IsNullOrWhiteSpace(key) ? throw new ClaudeException("Add your Claude API key in Settings first.") : new ApiClaudeClient(key.Trim());
    }

    private Task<string> AskClaudeAsync(WritingAction action, string text, IProgress<string>? progress, CancellationToken cancel) =>
        CreateClient(Settings).CompleteAsync(PromptBuilder.Build(Settings, action, text), progress, cancel);

    private async Task RunAsync(WritingAction action, Selection selection)
    {
        if (string.IsNullOrWhiteSpace(selection.Text) && action.Id != DefaultActions.AskId)
        {
            _tray.Notify("No text selected", "Select some text first. Apps that run as administrator can't be read.");
            return;
        }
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
            var result = TextTools.FitToOriginal(selection.Text, await AskClaudeAsync(action, selection.Text, null, job.Token));
            busy.Close();
            if (!await SelectionService.PasteAsync(selection.Window, result))
                ShowResult(action, selection, result, "You moved to another window, so nothing was replaced.");
        }
        catch (OperationCanceledException) { }
        catch (ClaudeException e) { _tray.Notify(action.Name + " did not work", e.Message); }
        catch (InvalidOperationException e) { _tray.Notify(action.Name + " did not work", e.Message); }
        finally
        {
            busy.Close();
            if (_job == job) _job = null;
        }
    }

    private void ShowResult(WritingAction action, Selection selection, string? ready, string? note)
    {
        var window = new ResultWindow(action.Name, canReplace: action.Output != OutputMode.Window && selection.Text.Length > 0,
            (progress, cancel) => AskClaudeAsync(action, selection.Text, progress, cancel), ready, note);
        window.Accepted += async text =>
        {
            window.Hide();
            WindowTools.BringToFront(selection.Window);
            var pasted = false;
            try { pasted = await SelectionService.PasteAsync(selection.Window, TextTools.FitToOriginal(selection.Text, text)); }
            catch (InvalidOperationException) { }
            if (pasted) window.Close();
            else window.ShowAgain("The original window could not be reached. Copy the text instead.");
        };
        window.Show();
        WindowTools.BringToFront(new WindowInteropHelper(window).Handle);
        window.Activate();
    }

    // ---- Settings and updates ----

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(SettingsStore.Copy(Settings), KeyVault.Read() is not null);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                ResumeHotkeys();
            };
            _settingsWindow.Show();
        }
        _settingsWindow.Activate();
    }

    internal void Apply(AppSettings settings)
    {
        settings.LastUpdateCheck = Settings.LastUpdateCheck;
        settings.SkippedVersion = Settings.SkippedVersion;
        settings.SetupDone = true;
        _store.Save(settings);
        Settings = settings;
        ResumeHotkeys(announceRefused: true);
    }

    internal async Task CheckForUpdatesAsync(bool asked)
    {
        if (!_updates.CanUpdate)
        {
            if (asked) _tray.Notify("Updates are not available", "This copy was not installed with the setup file.");
            return;
        }
        try
        {
            var update = await _updates.CheckAsync();
            Settings.LastUpdateCheck = DateTimeOffset.UtcNow;
            _store.Save(Settings);
            var version = update?.TargetFullRelease.Version.ToString();
            if (update is null)
            {
                if (asked) _tray.Notify("You are up to date", $"Version {UpdateService.CurrentVersion} is the newest.");
                return;
            }
            if (!asked && version == Settings.SkippedVersion) return;
            var window = new UpdateWindow(version!, update.TargetFullRelease.NotesMarkdown ?? "", progress => _updates.InstallAsync(update, progress));
            window.Skipped += () =>
            {
                Settings.SkippedVersion = version!;
                _store.Save(Settings);
            };
            window.Show();
            window.Activate();
        }
        catch (Exception e)
        {
            // The daily check stays quiet, for example when the PC is offline.
            LogError(e);
            if (asked) _tray.Notify("Could not check for updates", "Check your internet connection and try again.");
        }
    }
}
