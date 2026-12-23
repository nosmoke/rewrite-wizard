using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using RewriteWizard.Core;
using RewriteWizard.Native;

namespace RewriteWizard.Services;

/// <summary>What the icon and its list show. App is the name of the program, and Box is in screen pixels.</summary>
internal sealed record SuggestionView(string App, Rect Box, nint Window, IReadOnlyList<Suggestion> Items, bool Checking, bool CanCheckAll, bool WasChecked, string? Problem);

/// <summary>
/// Follows the text box that the user writes in, through the same Windows feature that screen readers use, and asks for corrections when
/// they pause. Works only in the apps that the user chose. Nothing that it reads is stored or logged.
/// </summary>
internal sealed class SuggestionService(Func<AiRequest, CancellationToken, Task<string>> ask, Func<string, bool, AiRequest> request) : IDisposable
{
    /// <summary>The apps to choose from, by the name of their program.</summary>
    public static (string Id, string Name)[] Apps => [("chrome", "Chrome"), ("msedge", "Edge"), ("notepad", Tr("Notepad")), (Word, "Word"), ("whatsapp.root", "WhatsApp")];

    private const string Word = "winword";

    private const int LongestText = 100_000;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5), Between = TimeSpan.FromSeconds(3), Settling = TimeSpan.FromSeconds(1), Still = TimeSpan.FromSeconds(1);

    // Everything below is used by the thread of this service alone, except the queue.
    private readonly ConcurrentQueue<Action> _todo = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly LiveCheck _check = new();
    private CancellationTokenSource? _stop;
    private HashSet<string> _apps = [];
    private AutomationElement? _box, _other, _left;
    private TextPattern? _pattern;
    private string _text = "";
    private DateTime _entered, _changed, _notBefore, _read;
    private bool _checking, _wasEmpty;
    private int _failures;
    private string? _problem;
    private (uint Id, string Name) _process;

    /// <summary>Null when there is nothing to show. Raised on the thread of this service.</summary>
    public event Action<SuggestionView?>? Changed;

    /// <summary>Starts, stops or changes the apps. Called from the window thread.</summary>
    public void Use(bool on, IEnumerable<string> apps)
    {
        var chosen = apps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!on || chosen.Count == 0)
        {
            Dispose();
            return;
        }
        Do(() => (_apps, _notBefore, _problem) = (chosen, default, null));
        if (_stop is not null) return;
        var stop = _stop = new CancellationTokenSource();
        new Thread(() => Follow(stop.Token)) { IsBackground = true, Name = "Suggestions" }.Start();
    }

    public void CheckAll() => Do(() =>
    {
        _check.CheckAll();
        (_notBefore, _problem, _changed) = (default, null, default);
    });

    public void Dismiss(Suggestion suggestion) => Do(() => _check.Dismiss(suggestion));

    public void Accept(params Suggestion[] suggestions) => Do(() => Put(suggestions));

    private void Do(Action action)
    {
        _todo.Enqueue(action);
        _wake.Set();
    }

    public void Dispose()
    {
        _stop?.Cancel();
        _stop = null;
        _wake.Set();
    }

    private void Follow(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            // The app that is read can close, hang or redraw its text box at any moment.
            try
            {
                while (_todo.TryDequeue(out var action)) action();
                Look(stop);
                _failures = 0;
            }
            // It answers with many kinds of errors, and none of them may close Rewrite Wizard.
            catch (Exception)
            {
                if (++_failures >= 3) Leave();
            }
            _wake.WaitOne(300);
        }
        Leave();
    }

    private void Leave()
    {
        if (_box is null) return;
        (_left, _box, _pattern, _text) = (_box, null, null, "");
        Changed?.Invoke(null);
    }

    private void Look(CancellationToken stop)
    {
        var window = Win32.GetForegroundWindow();
        if (window == 0 || !_apps.Contains(ProgramOf(window)) || Focused() is not { } focused)
        {
            _other = null;
            Leave();
            return;
        }
        if (_box is null || !Automation.Compare(focused, _box))
        {
            if (_other is not null && Automation.Compare(focused, _other)) return;
            Leave();
            if (PatternOf(focused) is not { } pattern)
            {
                _other = focused;
                return;
            }
            (_box, _pattern, _other) = (focused, pattern, null);
            _text = ReadBox() ?? "";
            _entered = _changed = _read = DateTime.UtcNow;
            _wasEmpty = string.IsNullOrWhiteSpace(_text);
            // Coming back to the same box is no new start: what was written there may still need a check.
            if (_left is null || !IsSame(focused, _left)) _check.Enter(_text);
        }
        var now = DateTime.UtcNow;
        string? text = _text;
        if (!InWord) text = ReadBox();
        // Reading a long document takes Word a moment, so it is only read once after each time that the user stops typing.
        else if (Win32.SinceLastInput() is var still && still >= Still && now - still >= _read)
        {
            _read = now;
            text = ReadBox();
        }
        if (text is null)
        {
            Changed?.Invoke(null);
            return;
        }
        if (text != _text)
        {
            (_text, _changed) = (text, now);
            // A page can fill its empty text box a moment after the user goes there. What the user typed or pasted that quickly still counts.
            if (now - _entered < Settling && _wasEmpty && Win32.SinceLastInput() > now - _entered) _check.Enter(text);
        }
        if (!_checking && now >= _notBefore && now - _changed >= Pause && _check.Next(text) is { } next) Ask(next, LiveCheck.IsOpen(text, next), stop);
        Changed?.Invoke(new(_process.Name.ToLowerInvariant(), _box.Current.BoundingRectangle, window, _check.For(text), _checking, _check.Waiting(text), _check.WasChecked(text), _problem));
    }

    private bool InWord => _process.Name.Equals(Word, StringComparison.OrdinalIgnoreCase);

    /// <summary>In Word, this is the whole document, and nothing when the user is in the ribbon, the search box or another part.</summary>
    private AutomationElement? Focused()
    {
        if (!InWord) return AutomationElement.FocusedElement;
        var focused = Win32.FocusedWindow();
        return focused != 0 && Win32.ClassName(focused) == "_WwG" ? AutomationElement.FromHandle(focused) : null;
    }

    private static bool IsSame(AutomationElement one, AutomationElement other)
    {
        try { return Automation.Compare(one, other); }
        catch (ElementNotAvailableException) { return false; }
    }

    private void Ask(string text, bool open, CancellationToken stop)
    {
        _checking = true;
        _ = Task.Run(async () =>
        {
            string? reply = null, problem = null;
            var wait = Between;
            try { reply = await ask(request(text, open), stop); }
            // A reached limit takes a while to pass.
            catch (AiException e) { (problem, wait) = (e.Message, TimeSpan.FromMinutes(e.Link is null ? 1 : 10)); }
            catch (OperationCanceledException) { }
            catch (Exception e) { (problem, wait) = (e.Message, TimeSpan.FromMinutes(1)); }
            Do(() =>
            {
                (_checking, _problem, _notBefore) = (false, problem, DateTime.UtcNow + wait);
                if (reply is not null) _check.Learn(text, reply, open);
            });
        }, CancellationToken.None);
    }

    private string ProgramOf(nint window)
    {
        Win32.GetWindowThreadProcessId(window, out var id);
        if (_process.Id == id) return _process.Name;
        using var process = Process.GetProcessById((int)id);
        _process = (id, process.ProcessName);
        return _process.Name;
    }

    /// <summary>Null for everything that is not a text box to write in, such as password fields, the address bar and the page itself.</summary>
    private static TextPattern? PatternOf(AutomationElement element)
    {
        var about = element.Current;
        if (about.IsPassword || !about.IsEnabled || !element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern)) return null;
        if (about.ClassName == "_WwG")
            return ((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true ? null : (TextPattern)pattern;
        if (about.FrameworkId != "Chrome")
            return about.ControlType == ControlType.Edit || about.ControlType == ControlType.Document ? (TextPattern)pattern : null;
        if (about.ControlType == ControlType.Document) return null;
        if (about.ControlType == ControlType.Edit)
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value) && ((ValuePattern)value).Current.IsReadOnly) return null;
        }
        // Some pages let people write in a part that they don't mark as a text box.
        else if (((TextPattern)pattern).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is not false) return null;
        // Boxes of the browser itself are not inside a page.
        for (var parent = TreeWalker.RawViewWalker.GetParent(element); parent is not null; parent = TreeWalker.RawViewWalker.GetParent(parent))
            if (parent.Current.ControlType == ControlType.Document) return (TextPattern)pattern;
        return null;
    }

    /// <summary>An empty box on a web page can give its own name as its text, such as "Type a message".</summary>
    private string? ReadBox()
    {
        var text = Read(_pattern!);
        return text is { Length: > 0 and < 100 } && text.Trim() == _box!.Current.Name.Trim() ? "" : text;
    }

    private static string? Read(TextPattern pattern)
    {
        var text = pattern.DocumentRange.GetText(LongestText + 1);
        return text.Length > LongestText ? null : Tidy(text);
    }

    // Web pages use non-breaking spaces where the user typed two in a row.
    private static string Tidy(string text) => text.Replace('\u00A0', ' ');

    // ---- Putting corrections in ----

    private void Put(Suggestion[] suggestions)
    {
        var window = Win32.GetForegroundWindow();
        // From the end, so that the places of the others stay right.
        foreach (var suggestion in suggestions.OrderByDescending(s => s.Start))
        {
            // An app that is still busy with the last correction can refuse to answer for a moment.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (!Put(suggestion, window)) return;
                    break;
                }
                catch (Exception) when (attempt < 4) { Thread.Sleep(100); }
            }
        }
        _problem = null;
    }

    /// <summary>Returns false when the text is no longer what the suggestion was made for, or can't be changed.</summary>
    private bool Put(Suggestion suggestion, nint window)
    {
        if (_pattern is null || Read(_pattern) is not { } text || !_check.For(text).Contains(suggestion)) return false;
        if (Find(_pattern, text, suggestion) is not { } range)
        {
            _problem = Tr("This text box does not let other apps change it. You can still type the correction yourself.");
            return false;
        }
        range.Select();
        // A busy web page selects the words only after a while. Typing before that would put the correction where the cursor still is.
        if (!Within(1500, () => _pattern.GetSelection() is [var selected] && IsAt(_pattern, selected, suggestion))) return false;
        if (Win32.GetForegroundWindow() != window || !Win32.SendText(suggestion.New)) return false;
        var expected = text[..suggestion.Start] + suggestion.New + text[(suggestion.Start + suggestion.Old.Length)..];
        var now = "";
        // The places of the others are only right in the text that was expected. Word can turn straight quotes into curly ones.
        if (!Within(4000, () => LiveCheck.IsSame(now = Read(_pattern) ?? "", expected))) return false;
        _text = _check.Accept(text, suggestion with { New = now.Substring(suggestion.Start, suggestion.New.Length) });
        _changed = DateTime.UtcNow;
        return true;
    }

    private static bool Within(int milliseconds, Func<bool> done)
    {
        for (var end = Environment.TickCount64 + milliseconds; Environment.TickCount64 < end; Thread.Sleep(25))
        {
            try
            {
                if (done()) return true;
            }
            catch (Exception) { } // The app is still busy.
        }
        return false;
    }

    /// <summary>Whether a range holds exactly the words that the suggestion replaces, in the right place.</summary>
    private static bool IsAt(TextPattern pattern, TextPatternRange range, Suggestion suggestion)
    {
        if (Tidy(range.GetText(-1)) != suggestion.Old) return false;
        var before = pattern.DocumentRange;
        before.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
        return before.GetText(-1).Length == suggestion.Start;
    }

    private static TextPatternRange? Find(TextPattern pattern, string text, Suggestion suggestion)
    {
        var all = pattern.DocumentRange;
        // The same words can be there several times.
        var rest = all.Clone();
        for (var at = text.IndexOf(suggestion.Old, StringComparison.Ordinal); at >= 0 && at <= suggestion.Start; at = text.IndexOf(suggestion.Old, at + suggestion.Old.Length, StringComparison.Ordinal))
        {
            if (rest.FindText(suggestion.Old, false, false) is not { } found) break;
            if (IsAt(pattern, found, suggestion)) return found;
            rest.MoveEndpointByRange(TextPatternRangeEndpoint.Start, found, TextPatternRangeEndpoint.End);
        }

        var counted = all.Clone();
        counted.MoveEndpointByRange(TextPatternRangeEndpoint.End, all, TextPatternRangeEndpoint.Start);
        counted.Move(TextUnit.Character, text[..suggestion.Start].Replace("\r\n", "\n").Length);
        counted.MoveEndpointByRange(TextPatternRangeEndpoint.End, counted, TextPatternRangeEndpoint.Start);
        counted.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, suggestion.Old.Length);
        return IsAt(pattern, counted, suggestion) ? counted : null;
    }
}
