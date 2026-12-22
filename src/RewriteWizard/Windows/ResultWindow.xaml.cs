using System.Windows;
using System.Windows.Input;
using RewriteWizard.Core;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class ResultWindow : Window
{
    private readonly Func<IProgress<string>, CancellationToken, Task<Answer>> _ask;
    private readonly bool _canReplace;
    private CancellationTokenSource _cancel = new();

    private Answer? _answer;
    private string? _link;

    /// <summary>The user wants this pasted. It can differ from the answer, since the box is editable.</summary>
    public event Action<Answer>? Accepted;

    public ResultWindow(string title, bool canReplace, Func<IProgress<string>, CancellationToken, Task<Answer>> ask, Answer? ready, string? note)
    {
        InitializeComponent();
        Title = title;
        _ask = ask;
        _canReplace = canReplace;
        if (!canReplace) Replace.Visibility = Visibility.Collapsed;
        ContentRendered += (_, _) =>
        {
            WindowTools.PlaceAtPointer(this);
            Opacity = 1;
        };
        Closed += (_, _) => _cancel.Cancel();
        Retry.Click += (_, _) => _ = LoadAsync();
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
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) Accept();
            else return;
            e.Handled = true;
        };
        if (ready is null) _ = LoadAsync();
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

    private async Task LoadAsync()
    {
        _cancel.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        SetBusy(true);
        ShowNote(null);
        _answer = null;
        ShowLink(null);
        Text.Clear();
        var progress = new Progress<string>(soFar =>
        {
            if (!cancel.IsCancellationRequested && Busy.Visibility == Visibility.Visible) Fill(FormattedText.Strip(soFar));
        });
        try
        {
            var result = await _ask(progress, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            Finish(result);
        }
        catch (OperationCanceledException) { }
        catch (AiException e)
        {
            if (cancel.IsCancellationRequested) return;
            SetBusy(false);
            // Half an answer must not look like a finished one.
            Text.Clear();
            Replace.IsEnabled = Copy.IsEnabled = false;
            ShowNote(e.Message);
            ShowLink(e.Link);
        }
    }

    private void ShowLink(string? link)
    {
        _link = link;
        Usage.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        Replace.Visibility = _canReplace && link is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Accept()
    {
        if (_canReplace && Replace.IsEnabled && Text.Text.Trim().Length > 0) Accepted?.Invoke(Current);
    }

    private bool Edited => _answer is null || Text.Text.ReplaceLineEndings("\n") != _answer.Text.Trim().ReplaceLineEndings("\n");

    private Answer Current => Edited || _answer!.Html is null ? new(Text.Text.ReplaceLineEndings("\r\n")) : _answer;

    private void Finish(Answer answer)
    {
        SetBusy(false);
        Fill(answer.Text.Trim());
        _answer = answer;
        ShowNote(answer.Html is not null && _canReplace ? "Bold text, links and lists will be kept, even though they don't show here." : null);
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
        Replace.IsEnabled = Copy.IsEnabled = Retry.IsEnabled = !busy;
    }

    private void ShowNote(string? note)
    {
        Note.Text = note ?? "";
        Note.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;
    }
}
