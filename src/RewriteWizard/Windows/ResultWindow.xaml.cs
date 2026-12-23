using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using RewriteWizard.Core;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class ResultWindow : Window
{
    private readonly Func<FollowUp?, IProgress<string>, CancellationToken, Task<Answer>> _ask;
    private readonly string? _original;
    private readonly Stack<Answer> _earlier = new();
    private CancellationTokenSource _cancel = new();

    private Answer? _answer;
    private FollowUp? _lastRequest;
    private string? _link;
    private bool _filling;
    private readonly DispatcherTimer _checkEdit = new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>The user wants this pasted.</summary>
    public event Action<Answer>? Accepted;

    public event Action<bool>? ShowChangesChosen;

    /// <param name="original">The text to compare with and replace, or null when the result is only shown.</param>
    public ResultWindow(string title, string? original, Func<FollowUp?, IProgress<string>, CancellationToken, Task<Answer>> ask, Answer? ready, string? note,
        bool showChanges)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        UiLanguage.FollowText(More);
        Title = title;
        _ask = ask;
        _original = original;
        ShowChanges.IsChecked = showChanges;
        if (original is null) Replace.Visibility = Visibility.Collapsed;
        ContentRendered += (_, _) =>
        {
            WindowTools.PlaceAtPointer(this);
            Opacity = 1;
            More.Focus();
        };
        Closed += (_, _) => _cancel.Cancel();
        Retry.Click += (_, _) => _ = LoadAsync(_lastRequest);
        Usage.Click += (_, _) =>
        {
            if (_link is not null) TrayIcon.OpenLink(_link);
        };
        Replace.Click += (_, _) => Accept();
        Copy.Click += async (_, _) =>
        {
            try
            {
                await ClipboardAccess.WriteTextAsync(Current, temporary: false);
                ShowNote(Tr("Copied."));
            }
            catch (InvalidOperationException e) { ShowNote(e.Message); }
        };
        // Not Click, which screen readers and voice control don't raise.
        ShowChanges.Checked += (_, _) => ChooseView();
        ShowChanges.Unchecked += (_, _) => ChooseView();
        Send.Click += (_, _) => AskForChange();
        Back.Click += (_, _) => GoBack();
        More.TextChanged += (_, _) => MoreHint.Visibility = More.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) Accept();
            else if (e.Key == Key.Enter && More.IsKeyboardFocused) AskForChange();
            else return;
            e.Handled = true;
        };
        if (ready is null) _ = LoadAsync(null);
        else
        {
            Finish(ready);
            if (note is not null) ShowNote(note);
        }
        _checkEdit.Tick += (_, _) =>
        {
            _checkEdit.Stop();
            if (IsBusy || _answer?.Html is null) return;
            ShowNote(Current.Html is null ? Tr("This change leaves no room for the formatting, so the text will be pasted without bold, links and lists.") : null);
        };
        Closed += (_, _) => _checkEdit.Stop();
        Rich.TextChanged += (_, _) =>
        {
            if (_filling) return;
            Text.Text = RichText();
            _checkEdit.Stop();
            _checkEdit.Start();
        };
        // The box shows the formatting that the text has. It is not an editor for new formatting, which could not be pasted.
        CommandManager.AddPreviewCanExecuteHandler(Rich, (_, e) =>
        {
            if (e.Command is not RoutedCommand { OwnerType: var owner, Name: var name } || owner != typeof(EditingCommands)) return;
            if (!new[] { "Toggle", "Align", "Increase", "Decrease", "Apply" }.Any(name.StartsWith) || name == nameof(EditingCommands.ToggleInsert)) return;
            e.CanExecute = false;
            e.Handled = true;
        });
        DataObject.AddPastingHandler(Rich, (_, e) =>
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText)) e.FormatToApply = DataFormats.UnicodeText;
            else e.CancelCommand();
        });
    }

    /// <summary>Shows a change that is already in the user's text.</summary>
    /// <param name="undo">Null when it can no longer be undone.</param>
    internal ResultWindow(string title, string original, string originalText, Answer result, Action? undo)
        : this(title, original, (_, _, _) => throw new NotSupportedException(), result,
            undo is null ? Tr("This is already in your text. You have typed since, so copy the original if you want it back.") : Tr("This is already in your text."), showChanges: true)
    {
        Ask.Visibility = Retry.Visibility = Replace.Visibility = Visibility.Collapsed;
        Replace.IsEnabled = false; // Also turns off Ctrl+Enter.
        Text.IsReadOnly = Rich.IsReadOnly = true;
        ShowChanges.ToolTip = null;
        CopyOriginal.Visibility = Visibility.Visible;
        CopyOriginal.Click += async (_, _) =>
        {
            try
            {
                await ClipboardAccess.WriteTextAsync(new(originalText), temporary: false);
                ShowNote(Tr("Copied."));
            }
            catch (InvalidOperationException e) { ShowNote(e.Message); }
        };
        Undo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
        Undo.Click += (_, _) =>
        {
            Close();
            undo?.Invoke();
        };
    }

    public void ShowAgain(string note)
    {
        Show();
        ShowNote(note);
    }

    private void ChooseView()
    {
        ShowChangesChosen?.Invoke(ShowChanges.IsChecked == true);
        ShowView();
    }

    private bool IsBusy => Busy.Visibility == Visibility.Visible;

    private void AskForChange()
    {
        var request = More.Text.Trim();
        if (IsBusy || request.Length == 0 || Text.Text.Trim().Length == 0) return;
        // Goes back the way the user left it, with the formatting that it still has.
        var current = Current;
        _ = LoadAsync(new(request, current.Html is null ? current.Text.ReplaceLineEndings("\n") : current.Reply, current.Html is not null));
    }

    private void GoBack()
    {
        if (IsBusy || !_earlier.TryPop(out var answer)) return;
        // "Try again" would otherwise repeat a request that the user just undid.
        _lastRequest = null;
        Restore(answer);
        ShowNote(null);
    }

    private void Restore(Answer answer)
    {
        _answer = answer;
        Fill(answer.Text.Trim());
        SetBusy(false);
    }

    private async Task LoadAsync(FollowUp? request)
    {
        _cancel.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        var before = Text.Text.Trim().Length > 0 && !IsBusy ? Current : null;
        SetBusy(true);
        ShowNote(null);
        _answer = null;
        ShowLink(null);
        Text.Clear();
        var progress = new Progress<string>(soFar =>
        {
            if (!cancel.IsCancellationRequested && IsBusy) Fill(FormattedText.Strip(soFar));
        });
        try
        {
            var result = await _ask(request, progress, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _lastRequest = request;
            if (before is not null) _earlier.Push(before);
            if (request is not null) More.Clear();
            Finish(result);
        }
        catch (OperationCanceledException) { }
        catch (AiException e)
        {
            if (cancel.IsCancellationRequested) return;
            // Half an answer must not look like a finished one.
            if (before is not null) Restore(before);
            else
            {
                Text.Clear();
                SetBusy(false);
                Replace.IsEnabled = Copy.IsEnabled = false;
            }
            ShowNote(e.Message);
            ShowLink(e.Link);
        }
    }

    private void ShowLink(string? link)
    {
        _link = link;
        Usage.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        // An earlier result can still be pasted.
        Replace.Visibility = _original is not null && (link is null || Text.Text.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Accept()
    {
        if (_original is not null && Replace.IsEnabled && Text.Text.Trim().Length > 0) Accepted?.Invoke(Current);
    }

    private bool Edited => _answer is null || Text.Text.ReplaceLineEndings("\n") != _answer.Text.Trim().ReplaceLineEndings("\n");

    private Answer Current => _answer?.Html is null ? new(Text.Text.ReplaceLineEndings("\r\n")) : Edited ? _answer.Edit(Text.Text) : _answer;

    private void Finish(Answer answer)
    {
        _answer = answer;
        Fill(answer.Text.Trim());
        SetBusy(false);
        ShowNote(null);
    }

    private void Fill(string text)
    {
        Text.FlowDirection = TextTools.IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Text.Text = text;
        if (IsBusy && _answer is null) return;
        _filling = true;
        Rich.Document = _answer?.Looks is { } looks ? Document(looks.Select(l => Dressed(l))) : new FlowDocument();
        Rich.IsUndoEnabled = false; // Undo must not bring back an earlier result.
        Rich.IsUndoEnabled = true;
        _filling = false;
    }

    /// <summary>The text in the box with formatting. The box adds one line break at the end.</summary>
    private string RichText()
    {
        var text = new TextRange(Rich.Document.ContentStart, Rich.Document.ContentEnd).Text;
        return text.EndsWith("\r\n") ? text[..^2] : text;
    }

    /// <summary>One paragraph for each line, so that Enter behaves the same everywhere.</summary>
    private FlowDocument Document(IEnumerable<Run> runs)
    {
        var document = new FlowDocument
        {
            FlowDirection = Text.FlowDirection, FontFamily = Text.FontFamily, FontSize = Text.FontSize, PagePadding = new(2, 0, 2, 0),
            TextAlignment = TextAlignment.Left,
        };
        var paragraph = new Paragraph { Margin = new(0) };
        document.Blocks.Add(paragraph);
        foreach (var run in runs)
        {
            var lines = run.Text.Split('\n');
            // The run keeps its look for the first line. The others get copies of it.
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) document.Blocks.Add(paragraph = new Paragraph { Margin = new(0) });
                if (lines[i].Length == 0) continue;
                paragraph.Inlines.Add(SameLook(run, lines[i]));
            }
        }
        return document;
    }

    private static Run SameLook(Run run, string text)
    {
        var copy = new Run(text) { FontWeight = run.FontWeight, FontStyle = run.FontStyle, TextDecorations = run.TextDecorations };
        if (run.Tag is not (string foreground, string background)) return copy;
        if (foreground.Length > 0) copy.SetResourceReference(TextElement.ForegroundProperty, foreground);
        if (background.Length > 0) copy.SetResourceReference(TextElement.BackgroundProperty, background);
        return copy;
    }

    /// <summary>A piece of text as it will look. Tag names its colors, which follow the theme.</summary>
    private static Run Dressed(LookPart part, DiffKind kind = DiffKind.Same)
    {
        bool Has(TextLook look) => part.Look.HasFlag(look);
        var decorations = new TextDecorationCollection();
        if (Has(TextLook.Underline) || Has(TextLook.Link) || kind == DiffKind.Added) decorations.Add(TextDecorations.Underline);
        if (Has(TextLook.Strike) || kind == DiffKind.Removed) decorations.Add(TextDecorations.Strikethrough);
        return new Run(part.Text)
        {
            FontWeight = Has(TextLook.Bold) ? FontWeights.Bold : FontWeights.Normal, FontStyle = Has(TextLook.Italic) ? FontStyles.Italic : FontStyles.Normal,
            TextDecorations = decorations,
            Tag = kind switch
            {
                DiffKind.Added => ("WizardAddedText", "WizardAdded"), DiffKind.Removed => ("WizardRemovedText", ""),
                _ => (Has(TextLook.Link) ? "WizardAccent" : "", ""),
            },
        };
    }

    private void SetBusy(bool busy)
    {
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        Text.IsReadOnly = busy;
        Replace.IsEnabled = Copy.IsEnabled = Retry.IsEnabled = Send.IsEnabled = Back.IsEnabled = !busy;
        Back.Visibility = _earlier.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowView();
    }

    /// <summary>Shows the marked changes or the text that can be edited.</summary>
    private void ShowView()
    {
        ShowChanges.Visibility = _original is null || IsBusy ? Visibility.Collapsed : Visibility.Visible;
        var parts = _original is null || IsBusy || Text.Text.Trim().Length == 0 ? null : TextDiff.Compare(_original, Text.Text);
        ShowChanges.IsEnabled = parts is not null;
        ShowChanges.Content = parts is null ? Tr("Too different to show changes") : Tr("Show changes");
        var show = parts is not null && ShowChanges.IsChecked == true;
        Changes.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        var rich = !show && !IsBusy && _answer?.Looks is not null;
        Rich.Visibility = rich ? Visibility.Visible : Visibility.Collapsed;
        Text.Visibility = show || rich ? Visibility.Collapsed : Visibility.Visible;
        if (show) Changes.Document = Document(Marked(parts!));
    }

    /// <summary>The changes, each piece with the formatting it has in the result.</summary>
    private IEnumerable<Run> Marked(IReadOnlyList<DiffPart> parts)
    {
        var looks = Current.Looks;
        var text = string.Concat(parts.Where(p => p.Kind != DiffKind.Removed).Select(p => p.Text));
        // After an edit, the numbers of a list can differ from what the user sees.
        var each = looks is not null && string.Concat(looks.Select(l => l.Text)) == text ? looks.SelectMany(l => Enumerable.Repeat(l.Look, l.Text.Length)).ToArray() : null;
        var at = 0;
        foreach (var part in parts)
        {
            if (each is null || part.Kind == DiffKind.Removed)
            {
                yield return Dressed(new(part.Text, TextLook.None), part.Kind);
                continue;
            }
            for (int from = 0, to = 1; to <= part.Text.Length; to++)
            {
                if (to < part.Text.Length && each[at + to] == each[at + from]) continue;
                yield return Dressed(new(part.Text[from..to], each[at + from]), part.Kind);
                from = to;
            }
            at += part.Text.Length;
        }
    }

    private void ShowNote(string? note)
    {
        Note.Text = note ?? "";
        Note.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
    }
}
