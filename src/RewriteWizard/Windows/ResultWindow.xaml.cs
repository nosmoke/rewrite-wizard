using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using RewriteWizard.Core;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class ResultWindow : Window
{
    /// <summary>A result as the user left it. It can differ from the answer, since the box is editable.</summary>
    private sealed record Version(Answer? Answer, string Text);

    private readonly Func<FollowUp?, IProgress<string>, CancellationToken, Task<Answer>> _ask;
    private readonly string? _original;
    private readonly Stack<Version> _earlier = new();
    private CancellationTokenSource _cancel = new();

    private Answer? _answer;
    private FollowUp? _lastRequest;
    private string? _link;

    /// <summary>The user wants this pasted.</summary>
    public event Action<Answer>? Accepted;

    public event Action<bool>? ShowChangesChosen;

    /// <param name="original">The text to compare with and replace, or null when the result is only shown.</param>
    public ResultWindow(string title, string? original, Func<FollowUp?, IProgress<string>, CancellationToken, Task<Answer>> ask, Answer? ready, string? note,
        bool showChanges)
    {
        InitializeComponent();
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
                ShowNote("Copied.");
            }
            catch (InvalidOperationException e) { ShowNote(e.Message); }
        };
        // Not Click, which screen readers and voice control don't raise.
        ShowChanges.Checked += (_, _) => ChooseView();
        ShowChanges.Unchecked += (_, _) => ChooseView();
        Send.Click += (_, _) => AskForChange();
        Back.Click += (_, _) => GoBack();
        More.TextChanged += (_, _) =>
        {
            MoreHint.Visibility = More.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            More.FlowDirection = TextTools.IsRightToLeft(More.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        };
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
        // Kept while the text is untouched. An edited text has no place for the formatting.
        Text.TextChanged += (_, _) =>
        {
            if (_answer?.Html is not null && Edited) ShowNote("You edited the text, so it will be pasted without bold, links and lists.");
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
        // An untouched result goes back with its formatting. An edited one goes back the way the user left it.
        var formatted = !Edited && _answer!.Html is not null;
        _ = LoadAsync(new(request, formatted ? _answer!.Reply : Text.Text.ReplaceLineEndings("\n"), formatted));
    }

    private void GoBack()
    {
        if (IsBusy || !_earlier.TryPop(out var version)) return;
        // "Try again" would otherwise repeat a request that the user just undid.
        _lastRequest = null;
        Restore(version);
        ShowNote(null);
    }

    private void Restore(Version version)
    {
        _answer = version.Answer;
        Fill(version.Text);
        SetBusy(false);
    }

    private async Task LoadAsync(FollowUp? request)
    {
        _cancel.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        var before = Text.Text.Trim().Length > 0 && !IsBusy ? new Version(_answer, Text.Text) : null;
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

    private Answer Current => Edited || _answer!.Html is null ? new(Text.Text.ReplaceLineEndings("\r\n")) : _answer;

    private void Finish(Answer answer)
    {
        _answer = answer;
        Fill(answer.Text.Trim());
        SetBusy(false);
        ShowNote(answer.Html is not null && _original is not null ? "Bold text, links and lists will be kept, even though they don't show here." : null);
    }

    private void Fill(string text)
    {
        Text.FlowDirection = TextTools.IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Text.Text = text;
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
        ShowChanges.Content = parts is null ? "Too different to show changes" : "Show changes";
        var show = parts is not null && ShowChanges.IsChecked == true;
        Changes.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Text.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (!show) return;
        var paragraph = new Paragraph { Margin = new(0) };
        foreach (var part in parts!) paragraph.Inlines.Add(Marked(part));
        Changes.Document = new FlowDocument(paragraph)
        {
            FlowDirection = Text.FlowDirection, FontFamily = Text.FontFamily, FontSize = Text.FontSize, PagePadding = new(2, 0, 2, 0),
            TextAlignment = TextAlignment.Left,
        };
    }

    private static Run Marked(DiffPart part)
    {
        var run = new Run(part.Text);
        if (part.Kind == DiffKind.Same) return run;
        var added = part.Kind == DiffKind.Added;
        run.TextDecorations = added ? TextDecorations.Underline : TextDecorations.Strikethrough;
        run.SetResourceReference(TextElement.ForegroundProperty, added ? "WizardAddedText" : "WizardRemovedText");
        if (added) run.SetResourceReference(TextElement.BackgroundProperty, "WizardAdded");
        return run;
    }

    private void ShowNote(string? note)
    {
        Note.Text = note ?? "";
        Note.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
    }
}
