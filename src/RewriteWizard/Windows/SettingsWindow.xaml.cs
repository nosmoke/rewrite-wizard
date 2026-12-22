using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using RewriteWizard.Core;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class SettingsWindow : Window
{
    /// <summary>The position of the What's new page.</summary>
    public const int WhatsNewPage = 4;

    private static readonly (string Id, string Name)[] Models =
    [
        ("claude-haiku-5-5", "Haiku 5.5, fastest and cheapest"),
        ("claude-sonnet-5-6", "Sonnet 5.6, in between"),
        ("claude-opus-5-6", "Opus 5.6, best writing"),
    ];

    private readonly AppSettings _settings;
    private readonly ObservableCollection<WritingAction> _actions;
    private readonly bool _hasKey;
    private Action? _skip;
    private Func<Task>? _install;

    /// <param name="settings">A copy. Nothing changes until the user saves.</param>
    public SettingsWindow(AppSettings settings, bool hasKey)
    {
        InitializeComponent();
        // Fits small laptop screens.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        _settings = settings;
        _hasKey = hasKey;
        _actions = new(settings.Actions);

        UseKey.IsChecked = settings.Connection == ConnectionKind.ApiKey;
        UseCode.IsChecked = !UseKey.IsChecked;
        UseKey.Checked += (_, _) => ShowConnection();
        UseCode.Checked += (_, _) => ShowConnection();
        KeyHint.Text = hasKey
            ? "A key is saved in Windows Credential Manager. Enter a new one only to replace it."
            : "It is stored in Windows Credential Manager on this PC.";
        GetKey.Click += (_, _) => TrayIcon.OpenLink("https://platform.claude.com/settings/keys");
        GetCode.Click += (_, _) => TrayIcon.OpenLink("https://code.claude.com/docs/en/quickstart");
        Test.Click += async (_, _) => await TestAsync();
        FillModels(Quick, settings.QuickModel);
        FillModels(Strong, settings.StrongModel);

        MenuKey.Shortcut = settings.MenuShortcut;
        MenuKey.Checked += ShowMessage;
        ActionKey.Checked += problem =>
        {
            ShowMessage(problem);
            RefreshList();
        };
        AddChoices(Output, (OutputMode.Replace, "Replace it straight away"), (OutputMode.Preview, "Show a preview first"),
            (OutputMode.Window, "Only show the result"));
        AddChoices(ActionModel, (ModelChoice.Quick, "The quick model"), (ModelChoice.Strong, "The rewriting model"));
        List.ItemsSource = _actions;
        List.SelectionChanged += (_, _) => ShowAction();
        ActionName.LostFocus += (_, _) => RefreshList();
        List.SelectedIndex = 0;
        Add.Click += (_, _) =>
        {
            _actions.Add(new WritingAction { Name = "New action", Instruction = "Describe what Claude should do with the text." });
            List.SelectedIndex = _actions.Count - 1;
            List.ScrollIntoView(List.SelectedItem);
            ActionName.Focus();
            ActionName.SelectAll();
        };
        Up.Click += (_, _) => Move(-1);
        Down.Click += (_, _) => Move(1);
        Delete.Click += (_, _) => DeleteSelected();
        Reset.Click += (_, _) => ResetSelected();
        ShowAction();

        Language1.Text = settings.Language1;
        Language2.Text = settings.Language2;
        StartWithWindows.IsChecked = settings.SetupDone ? Autostart.Enabled : true;
        KeepFormatting.IsChecked = settings.KeepFormatting;
        DailyCheck.IsChecked = settings.Updates == UpdateMode.AskDaily;
        Version.Text = $"You have version {UpdateService.CurrentVersion}.";
        Skip.Click += (_, _) => _skip?.Invoke();
        Install.Click += async (_, _) =>
        {
            if (_install is not null) await _install();
        };
        CheckNow.Click += async (_, _) => await CheckNowAsync();
        foreach (var release in ReleaseNotes.BuiltIn()) Releases.Children.Add(ReleaseCard(release));

        // The icon file holds several sizes. The largest one stays sharp.
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/icon.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(f => f.PixelWidth);
        AboutVersion.Text = $"Version {UpdateService.CurrentVersion}";
        SourceCode.Click += (_, _) => TrayIcon.OpenLink(UpdateService.Repository);
        ReportProblem.Click += (_, _) => TrayIcon.OpenLink(UpdateService.Repository + "/issues/new");
        CopyDetails.Click += async (_, _) => await CopyDetailsAsync();
        WritingTools.RequestNavigate += (_, e) => TrayIcon.OpenLink(e.Uri.AbsoluteUri);
        // Both files are installed next to the app, so they open without internet too.
        License.Click += (_, _) => OpenTextFile("LICENSE.txt");
        OtherLicenses.Click += (_, _) => OpenTextFile("THIRD-PARTY-NOTICES.txt");

        ThemeWindows.Tag = ThemePicture(dark: false, half: true);
        ThemeLight.Tag = ThemePicture(dark: false);
        ThemeDark.Tag = ThemePicture(dark: true);
        (settings.Theme switch { ThemeChoice.Light => ThemeLight, ThemeChoice.Dark => ThemeDark, _ => ThemeWindows }).IsChecked = true;
        // Shown straight away. App goes back to the saved theme when the window closes.
        foreach (var choice in new[] { ThemeWindows, ThemeLight, ThemeDark }) choice.Checked += (_, _) => ThemeService.Use(ChosenTheme);

        Save.Click += (_, _) =>
        {
            if (SaveAll()) Close();
        };
        Cancel.Click += (_, _) => Close();
        ShowConnection();
        Loaded += (_, _) =>
        {
            if (!hasKey && UseKey.IsChecked == true) Key.Focus();
            else ((TabItem)Tabs.SelectedItem).Focus();
        };
    }

    public void ShowPage(int page) => Tabs.SelectedIndex = page;

    private ThemeChoice ChosenTheme => ThemeLight.IsChecked == true ? ThemeChoice.Light
        : ThemeDark.IsChecked == true ? ThemeChoice.Dark : ThemeChoice.SameAsWindows;

    // ---- What's new ----

    private async Task CheckNowAsync()
    {
        CheckNow.IsEnabled = false;
        Version.Text = "Checking…";
        try
        {
            if (await ((App)Application.Current).CheckForUpdatesAsync(asked: true) is { } answer) Version.Text = answer;
        }
        finally { CheckNow.IsEnabled = true; }
    }

    /// <summary>Shows a version that can be installed, with its notes.</summary>
    public void ShowUpdate(string version, string notes, Func<Action<int>, Task> install)
    {
        Version.Text = $"Version {version} is ready to install. You have {UpdateService.CurrentVersion}.";
        UpdateTitle.Text = $"Version {version}";
        UpdateNotes.Children.Clear();
        AddNotes(UpdateNotes, ReleaseNotes.Parse(notes));
        UpdateCard.Visibility = Visibility.Visible;
        _skip = () =>
        {
            ((App)Application.Current).SkipVersion(version);
            UpdateCard.Visibility = Visibility.Collapsed;
            Version.Text = $"Version {version} is skipped. You have {UpdateService.CurrentVersion}.";
        };
        _install = async () =>
        {
            // The app restarts, which would lose changes made in this window.
            if (_settings.SetupDone && !SaveAll()) return;
            Install.IsEnabled = Skip.IsEnabled = CheckNow.IsEnabled = false;
            try { await install(percent => Dispatcher.BeginInvoke(() => Version.Text = $"Downloading… {percent}%")); }
            catch (Exception)
            {
                Version.Text = "The update could not be installed. Check your internet connection and try again.";
                Install.IsEnabled = Skip.IsEnabled = CheckNow.IsEnabled = true;
            }
        };
    }

    private static Border ReleaseCard(ReleaseNote release)
    {
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 4) };
        title.Children.Add(new TextBlock { Text = $"Version {release.Version}", FontSize = 16, FontWeight = FontWeights.SemiBold });
        if (release.Version == UpdateService.CurrentVersion)
        {
            var badge = new Border { CornerRadius = new(10), Padding = new(10, 2, 10, 2), Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            badge.SetResourceReference(Border.BackgroundProperty, "WizardHover");
            badge.Child = new TextBlock { Text = "You have this version", FontSize = 12, FontWeight = FontWeights.SemiBold };
            title.Children.Add(badge);
        }
        var content = new StackPanel();
        content.Children.Add(title);
        AddNotes(content, release.Lines);
        var card = new Border { Child = content };
        card.SetResourceReference(StyleProperty, "Card");
        return card;
    }

    private static void AddNotes(Panel panel, IReadOnlyList<NoteLine> lines)
    {
        foreach (var line in lines)
        {
            var text = new TextBlock { Text = line.Text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
            if (line.Kind == NoteKind.Heading) text.FontWeight = FontWeights.SemiBold;
            if (line.Kind != NoteKind.Bullet)
            {
                panel.Children.Add(text);
                continue;
            }
            var dot = new TextBlock { Text = "•", Width = 18, Margin = new(4, 4, 0, 4) };
            DockPanel.SetDock(dot, Dock.Left);
            panel.Children.Add(new DockPanel { Children = { dot, text } });
        }
    }

    // ---- About ----

    private static void OpenTextFile(string name) => TrayIcon.OpenLink(System.IO.Path.Combine(AppContext.BaseDirectory, name));

    private async Task CopyDetailsAsync()
    {
        var details = $"Rewrite Wizard {UpdateService.CurrentVersion}\r\nWindows {Environment.OSVersion.Version}\r\n"
            + $"Connection: {_settings.Connection}\r\nTheme: {_settings.Theme}\r\nKeep formatting: {_settings.KeepFormatting}";
        try
        {
            await ClipboardAccess.WriteTextAsync(new(details), temporary: false);
            ShowMessage("Copied. Paste it into your problem report.");
        }
        catch (InvalidOperationException e) { ShowMessage(e.Message); }
    }

    // ---- Appearance ----

    /// <summary>A small picture of the window. With <paramref name="half"/>, one corner is dark.</summary>
    private static Grid ThemePicture(bool dark, bool half = false)
    {
        static Grid Picture(bool dark)
        {
            static Brush Paint(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;
            Rectangle Bar(string color, double width, double height, double left, double top) => new()
            {
                Fill = Paint(color), Width = width, Height = height, RadiusX = 3, RadiusY = 3, Margin = new(left, top, left == 12 ? 0 : 12, 0),
                HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            var card = dark ? "#3B3735" : "#FFFFFF";
            var dim = dark ? "#6D6763" : "#B9B3B0";
            return new Grid
            {
                Children =
                {
                    new Rectangle { Fill = Paint(dark ? "#201E1D" : "#F4F2F1"), RadiusX = 6, RadiusY = 6, Stroke = Paint(dark ? "#3B3735" : "#E4DFDC") },
                    Bar(dark ? "#FF9A80" : "#C2331A", 36, 6, 12, 14), Bar(dim, 30, 6, 12, 28), Bar(dim, 34, 6, 12, 42),
                    Bar(card, double.NaN, 26, 62, 14), Bar(card, double.NaN, 34, 62, 48),
                },
            };
        }
        var picture = Picture(dark);
        if (!half) return picture;
        var corner = Picture(dark: true);
        corner.SizeChanged += (_, e) => corner.Clip = new PathGeometry(
            [new PathFigure(new(e.NewSize.Width, 0), [new PolyLineSegment([new(e.NewSize.Width, e.NewSize.Height), new(0, e.NewSize.Height)], true)], true)]);
        return new Grid { Children = { picture, corner } };
    }

    // ---- Connection ----

    private static void FillModels(ComboBox box, string current)
    {
        AddChoices(box, [.. Models]);
        // Keeps a model that was typed into the settings file by hand.
        if (Models.All(m => m.Id != current)) AddChoices(box, (current, current));
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == current);
    }

    private static void AddChoices<T>(ComboBox box, params (T Value, string Name)[] choices)
    {
        foreach (var (value, name) in choices) box.Items.Add(new ComboBoxItem { Tag = value, Content = name });
    }

    private void ShowConnection()
    {
        KeyPanel.Visibility = UseKey.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CodePanel.Visibility = UseCode.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TestResult.Text = "";
        if (UseCode.IsChecked == true)
        {
            var found = ClaudeCodeClient.Find() is not null;
            CodeStatus.Text = found ? "✓  Claude Code was found on this PC." : "Claude Code was not found on this PC.";
            GetCode.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ShowTest(string text) => TestResult.Text = text;

    private void ShowMessage(string? text) => Message.Text = text ?? "";

    private WritingAction? Selected => List.SelectedItem as WritingAction;

    private void ShowAction()
    {
        Editor.DataContext = Selected;
        Editor.IsEnabled = Selected is not null;
        Reset.Visibility = Selected is { } action && DefaultActions.Create().Any(a => a.Id == action.Id) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshList() => List.Items.Refresh();

    private void Move(int step)
    {
        int from = List.SelectedIndex, to = from + step;
        if (from >= 0 && to >= 0 && to < _actions.Count) _actions.Move(from, to);
    }

    private void DeleteSelected()
    {
        if (Selected is not { } action) return;
        var index = List.SelectedIndex;
        _actions.Remove(action);
        List.SelectedIndex = Math.Min(index, _actions.Count - 1);
        ShowMessage($"\"{action.Name}\" is deleted once you save.");
    }

    private void ResetSelected()
    {
        if (Selected is not { } action) return;
        var index = List.SelectedIndex;
        _actions[index] = DefaultActions.Create().Single(a => a.Id == action.Id);
        List.SelectedIndex = index;
    }

    private string? NewKey => Key.Password.Trim() is { Length: > 0 } key ? key : null;

    private void Collect()
    {
        _settings.Connection = UseCode.IsChecked == true ? ConnectionKind.ClaudeCode : ConnectionKind.ApiKey;
        _settings.QuickModel = (string)((ComboBoxItem)Quick.SelectedItem).Tag;
        _settings.StrongModel = (string)((ComboBoxItem)Strong.SelectedItem).Tag;
        _settings.MenuShortcut = MenuKey.Shortcut;
        _settings.Language1 = Language1.Text.Trim();
        _settings.Language2 = Language2.Text.Trim();
        _settings.KeepFormatting = KeepFormatting.IsChecked == true;
        _settings.Theme = ChosenTheme;
        _settings.Updates = DailyCheck.IsChecked == true ? UpdateMode.AskDaily : UpdateMode.Manual;
        _settings.Actions = [.. _actions];
    }

    private async Task TestAsync()
    {
        Test.IsEnabled = false;
        ShowTest("Asking Claude…");
        try
        {
            Collect();
            var client = App.CreateClient(_settings, NewKey);
            // The two models can have different limits, so both are tried.
            foreach (var model in new[] { ModelChoice.Quick, ModelChoice.Strong })
            {
                var action = new WritingAction { Instruction = "Correct the spelling.", Model = model };
                await client.CompleteAsync(PromptBuilder.Build(_settings, action, "It wroks."), null, default);
            }
            ShowTest("Claude answered. The connection works.");
        }
        catch (ClaudeException e) { ShowTest(e.Message); }
        finally { Test.IsEnabled = true; }
    }

    /// <summary>Returns false, with a message in the window, when something needs fixing first.</summary>
    private bool SaveAll()
    {
        Collect();
        if (_actions.Any(a => string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Instruction)))
        {
            ShowMessage("Every action needs a name and an instruction.");
            return false;
        }
        var clashes = Shortcut.FindDuplicates([("Menu", _settings.MenuShortcut), .. _actions.Where(a => a.Enabled).Select(a => (a.Name, a.Shortcut))]);
        if (clashes.Count > 0)
        {
            ShowMessage("Used more than once: " + string.Join("; ", clashes));
            return false;
        }
        if (_settings.Connection == ConnectionKind.ApiKey && NewKey is null && !_hasKey)
        {
            Tabs.SelectedIndex = 0;
            ShowMessage("Enter your API key, or choose Claude Code.");
            return false;
        }
        try
        {
            if (NewKey is { } key) KeyVault.Write(key);
            Autostart.Enabled = StartWithWindows.IsChecked == true;
            _settings.Normalize();
            ((App)Application.Current).Apply(_settings);
        }
        catch (Exception e) when (e is Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        {
            ShowMessage("The settings could not be saved: " + e.Message);
            return false;
        }
        return true;
    }
}
