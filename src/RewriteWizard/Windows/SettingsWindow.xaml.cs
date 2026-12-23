using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using RewriteWizard.Core;
using RewriteWizard.Core.OpenAi;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class SettingsWindow : Window
{
    /// <summary>The positions of pages that open from elsewhere.</summary>
    public const int WhatsNewPage = 6;
    public const int SuggestionsPage = 3;

    private static (string Id, string Name)[] Models =>
    [
        ("claude-haiku-5-5", Tr("Haiku 5.5, fastest and cheapest")),
        ("claude-sonnet-5-6", Tr("Sonnet 5.6, in between")),
        ("claude-opus-5-6", Tr("Opus 5.6, best writing")),
    ];

    private static (string Id, string Name)[] OpenAiModels =>
    [
        ("gpt-6-luna", Tr("GPT-6 Luna, fastest and cheapest")),
        ("gpt-6.1-terra", Tr("GPT-6.1 Terra, in between")),
        ("gpt-6.2-sol", Tr("GPT-6.2 Sol, for everyday work")),
        ("gpt-6.3-astra", Tr("GPT-6.3 Astra, most capable and most expensive")),
    ];

    private readonly AppSettings _settings;
    private readonly ObservableCollection<WritingAction> _actions;
    private readonly bool _hasKey = KeyVault.Read(KeyVault.Claude) is not null;
    private readonly bool _hasOpenAiKey = KeyVault.Read(KeyVault.OpenAi) is not null;
    private ConnectionKind? _shownModels;
    private CancellationTokenSource? _signIn;
    private Action? _skip;
    private Func<Task>? _install;

    /// <param name="settings">A copy. Nothing changes until the user saves.</param>
    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        foreach (var box in new[] { Samples, WordsToUse, WordsToAvoid, Language1, Language2, ActionName, Instruction }) UiLanguage.FollowText(box);
        // Fits small laptop screens.
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        _settings = settings;
        _actions = new(settings.Actions);

        (settings.Connection switch
        {
            ConnectionKind.ClaudeCode => UseCode, ConnectionKind.ChatGptPlan => UsePlan, ConnectionKind.OpenAiKey => UseOpenAi, _ => UseKey,
        }).IsChecked = true;
        foreach (var choice in new[] { UseKey, UseCode, UsePlan, UseOpenAi }) choice.Checked += (_, _) => ShowConnection();
        static string Hint(bool saved) => saved
            ? Tr("A key is saved in Windows Credential Manager. Enter a new one only to replace it.")
            : Tr("It is stored in Windows Credential Manager on this PC.");
        KeyHint.Text = Hint(_hasKey);
        OpenAiKeyHint.Text = Hint(_hasOpenAiKey);
        GetOpenAiKey.Click += (_, _) => TrayIcon.OpenLink("https://platform.openai.com/api-keys");
        SignIn.Click += async (_, _) => await SignInAsync(another: false);
        SignInOther.Click += async (_, _) => await SignInAsync(another: true);
        CancelSignIn.Click += (_, _) => _signIn?.Cancel();
        SignOut.Click += async (_, _) => await SignOutAsync();
        ManageUsage.Click += (_, _) => TrayIcon.OpenLink(OpenAiEndpoints.UsagePage);
        GotIt.Click += (_, _) => FirstUse.Visibility = Visibility.Collapsed;
        Closed += (_, _) => _signIn?.Cancel();
        GetKey.Click += (_, _) => TrayIcon.OpenLink("https://platform.claude.com/settings/keys");
        GetCode.Click += (_, _) => TrayIcon.OpenLink("https://code.claude.com/docs/en/quickstart");
        Test.Click += async (_, _) => await TestAsync();

        MenuKey.Shortcut = settings.MenuShortcut;
        MenuKey.Checked += ShowMessage;
        RepeatKey.Shortcut = settings.RepeatShortcut ?? "";
        RepeatKey.Checked += ShowMessage;
        AllTextKey.Shortcut = settings.AllTextShortcut ?? "";
        AllTextKey.Checked += ShowMessage;
        FillAllText(settings.AllTextAction ?? "");
        _actions.CollectionChanged += (_, _) => FillAllText(ChosenForAllText);
        ActionKey.Checked += problem =>
        {
            ShowMessage(problem);
            RefreshList();
        };
        AddChoices(Output, (OutputMode.Replace, Tr("Replace it straight away")), (OutputMode.Preview, Tr("Show a preview first")),
            (OutputMode.Window, Tr("Only show the result")));
        AddChoices(ActionModel, (ModelChoice.Quick, Tr("The quick model")), (ModelChoice.Strong, Tr("The rewriting model")));
        List.ItemsSource = _actions;
        List.SelectionChanged += (_, _) => ShowAction();
        ActionName.LostFocus += (_, _) => RefreshList();
        List.SelectedIndex = 0;
        Add.Click += (_, _) =>
        {
            _actions.Add(new WritingAction { Name = Tr("New action"), MyStyle = true, Instruction = Tr("Describe what should be done with the text.") });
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

        Samples.Text = settings.StyleSamples;
        WordsToUse.Text = settings.WordsToUse;
        WordsToAvoid.Text = settings.WordsToAvoid;
        // Each language is written in itself, so that it can always be found.
        AddChoices(AppLanguage, (LanguageChoice.SameAsWindows, Tr("Same as Windows")), (LanguageChoice.English, "English"), (LanguageChoice.Hebrew, "עברית"));
        AppLanguage.SelectedIndex = (int)settings.AppLanguage;
        Language1.Text = settings.Language1;
        Language2.Text = settings.Language2;
        StartWithWindows.IsChecked = settings.SetupDone ? Autostart.Enabled : true;
        KeepFormatting.IsChecked = settings.KeepFormatting;
        MouseMenu.IsChecked = settings.MouseMenu;
        ShowFixes.IsChecked = settings.ShowFixes;
        Suggest.IsChecked = settings.Suggestions;
        foreach (var (id, name) in SuggestionService.Apps)
        {
            var app = new CheckBox { Tag = id, Content = name, IsChecked = settings.SuggestIn.Contains(id), Margin = new(0, 2, 24, 2) };
            AutomationProperties.SetAutomationId(app, "SuggestIn-" + id);
            SuggestIn.Children.Add(app);
        }
        DailyCheck.IsChecked = settings.Updates == UpdateMode.AskDaily;
        Version.Text = Tr("You have version {0}.", UpdateService.CurrentVersion);
        Skip.Click += (_, _) => _skip?.Invoke();
        Install.Click += async (_, _) =>
        {
            if (_install is not null) await _install();
        };
        CheckNow.Click += async (_, _) => await CheckNowAsync();
        foreach (var release in ReleaseNotes.BuiltIn(Texts.IsHebrew)) Releases.Children.Add(ReleaseCard(release));

        // The icon file holds several sizes. The largest one stays sharp.
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/icon.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(f => f.PixelWidth);
        AboutVersion.Text = Tr("Version {0}", UpdateService.CurrentVersion);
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
            if (!_hasKey && UseKey.IsChecked == true) Key.Focus();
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
        Version.Text = Tr("Checking…");
        try
        {
            if (await ((App)Application.Current).CheckForUpdatesAsync(asked: true) is { } answer) Version.Text = answer;
        }
        finally { CheckNow.IsEnabled = true; }
    }

    /// <summary>Shows a version that can be installed, with its notes.</summary>
    public void ShowUpdate(string version, string notes, Func<Action<int>, Task> install)
    {
        Version.Text = Tr("Version {0} is ready to install. You have {1}.", version, UpdateService.CurrentVersion);
        UpdateTitle.Text = Tr("Version {0}", version);
        UpdateNotes.Children.Clear();
        AddNotes(UpdateNotes, ReleaseNotes.Parse(notes));
        UpdateCard.Visibility = Visibility.Visible;
        _skip = () =>
        {
            ((App)Application.Current).SkipVersion(version);
            UpdateCard.Visibility = Visibility.Collapsed;
            Version.Text = Tr("Version {0} is skipped. You have {1}.", version, UpdateService.CurrentVersion);
        };
        _install = async () =>
        {
            // The app restarts, which would lose changes made in this window.
            if (_settings.SetupDone && !SaveAll()) return;
            Install.IsEnabled = Skip.IsEnabled = CheckNow.IsEnabled = false;
            try { await install(percent => Dispatcher.BeginInvoke(() => Version.Text = Tr("Downloading… {0}%", percent))); }
            catch (Exception e)
            {
                Version.Text = Tr("The update was not installed.") + " " + UpdateProblem.Explain(e);
                Install.IsEnabled = Skip.IsEnabled = CheckNow.IsEnabled = true;
            }
        };
    }

    private static Border ReleaseCard(ReleaseNote release)
    {
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 0, 4) };
        title.Children.Add(new TextBlock { Text = Tr("Version {0}", release.Version), FontSize = 16, FontWeight = FontWeights.SemiBold });
        if (release.Version == UpdateService.CurrentVersion)
        {
            var badge = new Border { CornerRadius = new(10), Padding = new(10, 2, 10, 2), Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            badge.SetResourceReference(Border.BackgroundProperty, "WizardHover");
            badge.Child = new TextBlock { Text = Tr("You have this version"), FontSize = 12, FontWeight = FontWeights.SemiBold };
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
            ShowMessage(Tr("Copied. Paste it into your problem report."));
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

    private ConnectionKind ChosenConnection => UseCode.IsChecked == true ? ConnectionKind.ClaudeCode
        : UsePlan.IsChecked == true ? ConnectionKind.ChatGptPlan : UseOpenAi.IsChecked == true ? ConnectionKind.OpenAiKey : ConnectionKind.ApiKey;

    /// <summary>Remembers the models on screen, for the connection they belong to.</summary>
    private void KeepModels()
    {
        if (_shownModels is { } shown) _settings.ChooseModels(shown, (string)((ComboBoxItem)Quick.SelectedItem).Tag, (string)((ComboBoxItem)Strong.SelectedItem).Tag);
    }

    private void ShowModels(IReadOnlyList<ChatGptModel>? fromPlan = null)
    {
        KeepModels();
        var connection = ChosenConnection;
        (string Id, string Name)[] models = connection switch
        {
            ConnectionKind.ChatGptPlan => [("", Tr("Automatic")), .. (fromPlan ?? []).Select(m => (m.Id, m.Name))],
            ConnectionKind.OpenAiKey => OpenAiModels,
            _ => Models,
        };
        var (quick, strong) = _settings.ModelsFor(connection);
        FillModels(Quick, models, quick);
        FillModels(Strong, models, strong);
        _shownModels = connection;
    }

    /// <summary>The list depends on the plan, so ChatGPT is asked for it.</summary>
    private async Task LoadPlanModelsAsync()
    {
        if (!App.ChatGpt.SignedIn) return;
        try
        {
            var models = await App.ChatGpt.ModelsAsync(default);
            if (ChosenConnection == ConnectionKind.ChatGptPlan) ShowModels(models);
        }
        // "Automatic" still works, and the sign-in may just have ended.
        catch (AiException e)
        {
            if (ChosenConnection != ConnectionKind.ChatGptPlan) return;
            ShowPlan();
            ShowTest(e.Message);
        }
    }

    // ---- ChatGPT sign-in ----

    private void ShowPlan(string? status = null)
    {
        static Visibility When(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
        var account = App.ChatGpt.Account;
        var connected = App.ChatGpt.SignedIn;
        var waiting = _signIn is not null;
        SignIn.Visibility = When(!connected && !waiting);
        SignInOther.Visibility = When(!connected && !waiting && account?.ClientId is not null);
        CancelSignIn.Visibility = When(waiting);
        ManageUsage.Visibility = SignOut.Visibility = When(connected && !waiting);
        PlanStatus.Text = status ?? (waiting ? Tr("Finish signing in in your browser, then come back here.")
            : connected ? (account!.Email is { } email ? Tr("✓  Using ChatGPT plan, connected as {0}", email) : Tr("✓  Using ChatGPT plan"))
            : Tr("Not connected yet."));
    }

    private async Task SignInAsync(bool another)
    {
        var first = App.ChatGpt.Account?.ClientId is null;
        using var cancel = _signIn = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        ShowTest("");
        ShowPlan();
        string? problem = null;
        try { await App.ChatGpt.SignInAsync(TrayIcon.OpenLink, another, cancel.Token); }
        catch (OperationCanceledException) { problem = Tr("The sign-in was cancelled."); }
        catch (AiException e) { problem = e.Message; }
        catch (Win32Exception) { problem = Tr("Your browser could not be opened."); }
        _signIn = null;
        if (!IsVisible) return;
        ShowPlan(problem);
        WindowTools.BringToFront(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        if (problem is not null) return;
        if (first) FirstUse.Visibility = Visibility.Visible;
        await LoadPlanModelsAsync();
    }

    private async Task SignOutAsync()
    {
        SignOut.IsEnabled = false;
        try
        {
            var confirmed = await App.ChatGpt.SignOutAsync();
            FirstUse.Visibility = Visibility.Collapsed;
            ShowPlan(confirmed ? Tr("Signed out.") : Tr("Signed out on this PC, but OpenAI could not be told. You can also disconnect Rewrite Wizard in your ChatGPT settings."));
        }
        catch (AiException e) { ShowPlan(e.Message); }
        finally { SignOut.IsEnabled = true; }
    }

    private static void FillModels(ComboBox box, (string Id, string Name)[] models, string current)
    {
        box.Items.Clear();
        AddChoices(box, models);
        // Keeps a model that was typed into the settings file by hand, or that the plan's list does not show yet.
        if (models.All(m => m.Id != current)) AddChoices(box, (current, current));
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
        PlanPanel.Visibility = UsePlan.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        OpenAiPanel.Visibility = UseOpenAi.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TestResult.Text = "";
        ShowModels();
        if (UsePlan.IsChecked == true)
        {
            ShowPlan();
            _ = LoadPlanModelsAsync();
        }
        if (UseCode.IsChecked == true)
        {
            var found = ClaudeCodeClient.Find() is not null;
            CodeStatus.Text = found ? Tr("✓  Claude Code was found on this PC.") : Tr("Claude Code was not found on this PC.");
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

    private void RefreshList()
    {
        List.Items.Refresh();
        FillAllText(ChosenForAllText);
    }

    private string ChosenForAllText => (string)((ComboBoxItem)AllTextAction.SelectedItem).Tag;

    /// <summary>Offers the actions under their current names. A deleted one makes room for the menu.</summary>
    private void FillAllText(string chosen)
    {
        AllTextAction.Items.Clear();
        AddChoices(AllTextAction, [("", Tr("The menu")), .. _actions.Select(a => (a.Id, a.Name))]);
        AllTextAction.SelectedItem = AllTextAction.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == chosen) ?? AllTextAction.Items[0];
    }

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
        ShowMessage(Tr("\"{0}\" is deleted once you save.", action.Name));
    }

    private void ResetSelected()
    {
        if (Selected is not { } action) return;
        var index = List.SelectedIndex;
        var original = DefaultActions.Create().Single(a => a.Id == action.Id);
        DefaultActions.TranslateNames([original], Texts.IsHebrew);
        original.MyStyle = DefaultActions.UsesStyle(original.Id);
        _actions[index] = original;
        List.SelectedIndex = index;
    }

    private string? NewKey => Key.Password.Trim() is { Length: > 0 } key ? key : null;
    private string? NewOpenAiKey => OpenAiKey.Password.Trim() is { Length: > 0 } key ? key : null;

    private void Collect()
    {
        _settings.Connection = ChosenConnection;
        KeepModels();
        _settings.MenuShortcut = MenuKey.Shortcut;
        _settings.RepeatShortcut = RepeatKey.Shortcut;
        _settings.AllTextShortcut = AllTextKey.Shortcut;
        _settings.AllTextAction = ChosenForAllText;
        _settings.StyleSamples = Samples.Text.Trim();
        _settings.WordsToUse = WordsToUse.Text.Trim();
        _settings.WordsToAvoid = WordsToAvoid.Text.Trim();
        _settings.AppLanguage = (LanguageChoice)((ComboBoxItem)AppLanguage.SelectedItem).Tag;
        _settings.Language1 = Language1.Text.Trim();
        _settings.Language2 = Language2.Text.Trim();
        _settings.KeepFormatting = KeepFormatting.IsChecked == true;
        _settings.MouseMenu = MouseMenu.IsChecked == true;
        _settings.ShowFixes = ShowFixes.IsChecked == true;
        _settings.Suggestions = Suggest.IsChecked == true;
        _settings.SuggestIn = [.. SuggestIn.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag)];
        _settings.Theme = ChosenTheme;
        _settings.Updates = DailyCheck.IsChecked == true ? UpdateMode.AskDaily : UpdateMode.Manual;
        _settings.Actions = [.. _actions];
    }

    private async Task TestAsync()
    {
        Test.IsEnabled = false;
        Collect();
        var assistant = _settings.AssistantName;
        ShowTest(Tr("Asking {0}…", assistant));
        try
        {
            var client = App.CreateClient(_settings, _settings.Connection == ConnectionKind.OpenAiKey ? NewOpenAiKey : NewKey);
            // The two models can have different limits, so both are tried.
            foreach (var model in new[] { ModelChoice.Quick, ModelChoice.Strong })
            {
                var action = new WritingAction { Instruction = "Correct the spelling.", Model = model };
                await client.CompleteAsync(PromptBuilder.Build(_settings, action, "It wroks."), null, default);
            }
            ShowTest(Tr("{0} answered. The connection works.", assistant));
        }
        catch (AiException e) { ShowTest(e.Message); }
        finally { Test.IsEnabled = true; }
    }

    /// <summary>Returns false, with a message in the window, when something needs fixing first.</summary>
    private bool SaveAll()
    {
        Collect();
        if (_actions.Any(a => string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Instruction)))
        {
            ShowMessage(Tr("Every action needs a name and an instruction."));
            return false;
        }
        var clashes = Shortcut.FindDuplicates([(Tr("Menu"), _settings.MenuShortcut), (Tr("Repeat the last action"), _settings.RepeatShortcut ?? ""),
            (Tr("Use on all the text"), _settings.AllTextShortcut ?? ""), .. _actions.Where(a => a.Enabled).Select(a => (a.Name, a.Shortcut))]);
        if (clashes.Count > 0)
        {
            ShowMessage(Tr("Used more than once: {0}", string.Join("; ", clashes)));
            return false;
        }
        var missing = _settings.Connection switch
        {
            ConnectionKind.ApiKey when NewKey is null && !_hasKey => Tr("Enter your {0} API key, or choose another connection.", "Claude"),
            ConnectionKind.OpenAiKey when NewOpenAiKey is null && !_hasOpenAiKey => Tr("Enter your {0} API key, or choose another connection.", "OpenAI"),
            ConnectionKind.ChatGptPlan when !App.ChatGpt.SignedIn => Tr("Choose Continue with ChatGPT first, or pick another connection."),
            _ => null,
        };
        if (missing is not null)
        {
            Tabs.SelectedIndex = 0;
            ShowMessage(missing);
            return false;
        }
        try
        {
            if (NewKey is { } key) KeyVault.Write(key, KeyVault.Claude);
            if (NewOpenAiKey is { } openAiKey) KeyVault.Write(openAiKey, KeyVault.OpenAi);
            Autostart.Enabled = StartWithWindows.IsChecked == true;
            _settings.Normalize();
            ((App)Application.Current).Apply(_settings);
        }
        catch (Exception e) when (e is Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        {
            ShowMessage(Tr("The settings could not be saved: {0}", e.Message));
            return false;
        }
        return true;
    }
}
