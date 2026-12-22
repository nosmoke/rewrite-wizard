using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using RewriteWizard.Core;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class SettingsWindow : Window
{
    private static readonly (string Id, string Name)[] Models =
    [
        ("claude-haiku-5-5", "Haiku 5.5, fastest and cheapest"),
        ("claude-sonnet-5-6", "Sonnet 5.6, in between"),
        ("claude-opus-5-6", "Opus 5.6, best writing"),
    ];

    private readonly AppSettings _settings;
    private readonly ObservableCollection<WritingAction> _actions;
    private readonly bool _hasKey;

    /// <param name="settings">A copy. Nothing changes until the user saves.</param>
    public SettingsWindow(AppSettings settings, bool hasKey)
    {
        InitializeComponent();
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
        DailyCheck.IsChecked = settings.Updates == UpdateMode.AskDaily;
        Version.Text = $"You have version {UpdateService.CurrentVersion}.";
        CheckNow.Click += async (_, _) => await ((App)Application.Current).CheckForUpdatesAsync(asked: true);

        Save.Click += (_, _) => SaveAll();
        Cancel.Click += (_, _) => Close();
        ShowConnection();
        Loaded += (_, _) =>
        {
            if (!hasKey && UseKey.IsChecked == true) Key.Focus();
            else ((TabItem)Tabs.SelectedItem).Focus();
        };
    }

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
        if (UseCode.IsChecked == true)
            CodeStatus.Text = ClaudeCodeClient.Find() is { } path ? $"Found Claude Code at {path}." : "Claude Code was not found on this PC.";
    }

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
        _settings.Updates = DailyCheck.IsChecked == true ? UpdateMode.AskDaily : UpdateMode.Manual;
        _settings.Actions = [.. _actions];
    }

    private async Task TestAsync()
    {
        Test.IsEnabled = false;
        ShowMessage("Asking Claude…");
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
            ShowMessage("Claude answered. The connection works.");
        }
        catch (ClaudeException e) { ShowMessage(e.Message); }
        finally { Test.IsEnabled = true; }
    }

    private void SaveAll()
    {
        Collect();
        if (_actions.Any(a => string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Instruction)))
        {
            ShowMessage("Every action needs a name and an instruction.");
            return;
        }
        var clashes = Shortcut.FindDuplicates([("Menu", _settings.MenuShortcut), .. _actions.Where(a => a.Enabled).Select(a => (a.Name, a.Shortcut))]);
        if (clashes.Count > 0)
        {
            ShowMessage("Used more than once: " + string.Join("; ", clashes));
            return;
        }
        if (_settings.Connection == ConnectionKind.ApiKey && NewKey is null && !_hasKey)
        {
            Tabs.SelectedIndex = 0;
            ShowMessage("Enter your API key, or choose Claude Code.");
            return;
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
            return;
        }
        Close();
    }
}
