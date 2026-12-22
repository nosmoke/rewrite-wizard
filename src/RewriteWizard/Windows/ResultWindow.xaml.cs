using System.Windows;
using System.Windows.Input;
using RewriteWizard.Core;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class ResultWindow : Window
{
    private readonly Func<IProgress<string>, CancellationToken, Task<string>> _ask;
    private readonly bool _canReplace;
    private CancellationTokenSource _cancel = new();

    /// <summary>The user wants this text pasted. It can differ from Claude's answer, since the box is editable.</summary>
    public event Action<string>? Accepted;

    public ResultWindow(string title, bool canReplace, Func<IProgress<string>, CancellationToken, Task<string>> ask, string? ready, string? note)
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
        Replace.Click += (_, _) => Accept();
        Copy.Click += async (_, _) =>
        {
            try
            {
                await ClipboardAccess.WriteTextAsync(Text.Text.ReplaceLineEndings("\r\n"), temporary: false);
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
            Fill(ready);
            SetBusy(false);
        }
        ShowNote(note);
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
        Text.Clear();
        var progress = new Progress<string>(soFar =>
        {
            if (!cancel.IsCancellationRequested && Busy.Visibility == Visibility.Visible) Fill(soFar);
        });
        try
        {
            var result = await _ask(progress, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            SetBusy(false);
            Fill(result.Trim());
        }
        catch (OperationCanceledException) { }
        catch (ClaudeException e)
        {
            if (cancel.IsCancellationRequested) return;
            SetBusy(false);
            // Half an answer must not look like a finished one.
            Text.Clear();
            Replace.IsEnabled = Copy.IsEnabled = false;
            ShowNote(e.Message);
        }
    }

    private void Accept()
    {
        if (_canReplace && Replace.IsEnabled && Text.Text.Trim().Length > 0) Accepted?.Invoke(Text.Text);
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
