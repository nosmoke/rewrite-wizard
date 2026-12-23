using RewriteWizard.Core;
using RewriteWizard.Native;

namespace RewriteWizard.Services;

internal sealed record Selection(nint Window, string Text, FormattedText? Formatted = null);

/// <summary>Reads the selected text from the active app, and pastes a result back over it.</summary>
internal static class SelectionService
{
    private static readonly int[] Modifiers = [Win32.VK_CONTROL, Win32.VK_SHIFT, Win32.VK_MENU, Win32.VK_LWIN, Win32.VK_RWIN];
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <param name="all">Selects all the text in the app first, the way Ctrl+A does.</param>
    public static async Task<Selection> CaptureAsync(bool all = false)
    {
        await OneAtATime.WaitAsync();
        try
        {
            var window = Win32.GetForegroundWindow();
            await ReleaseModifiersAsync();
            var saved = await ClipboardAccess.SaveAsync();
            var before = Win32.GetClipboardSequenceNumber();
            var text = "";
            byte[]? html = null;
            // In a terminal, Ctrl+C would stop the running program when nothing is selected.
            var terminal = Win32.ClassName(window) is "CASCADIA_HOSTING_WINDOW_CLASS" or "ConsoleWindowClass";
            var key = terminal ? Win32.VK_INSERT : 'C';
            // A terminal would select its whole output, or only move the cursor.
            if (all && !terminal)
            {
                Win32.SendKeys((Win32.VK_CONTROL, false), ('A', false), ('A', true), (Win32.VK_CONTROL, true));
                await Task.Delay(120);
            }
            Win32.SendKeys((Win32.VK_CONTROL, false), (key, false), (key, true), (Win32.VK_CONTROL, true));
            for (var waited = 0; waited < 800; waited += 20)
            {
                await Task.Delay(20);
                if (Win32.GetClipboardSequenceNumber() == before) continue;
                await Task.Delay(30); // Some apps write in several steps.
                (text, html) = await ClipboardAccess.ReadTextAsync();
                break;
            }
            if (Win32.GetClipboardSequenceNumber() != before) await ClipboardAccess.RestoreAsync(saved);
            return new Selection(window, text, FormattedText.Read(html, text));
        }
        finally { OneAtATime.Release(); }
    }

    /// <summary>Returns false, without pasting, when the original window is no longer in front.</summary>
    public static async Task<bool> PasteAsync(nint window, Answer answer)
    {
        await OneAtATime.WaitAsync();
        try
        {
            for (var waited = 0; Win32.GetForegroundWindow() != window; waited += 20)
            {
                if (waited >= 600) return false;
                await Task.Delay(20);
            }
            await ReleaseModifiersAsync();
            var saved = await ClipboardAccess.SaveAsync();
            await ClipboardAccess.WriteTextAsync(answer, temporary: true);
            var ours = Win32.GetClipboardSequenceNumber();
            if (Win32.GetForegroundWindow() != window)
            {
                await ClipboardAccess.RestoreAsync(saved);
                return false;
            }
            Win32.SendKeys((Win32.VK_CONTROL, false), ('V', false), ('V', true), (Win32.VK_CONTROL, true));
            // The app reads the clipboard when it gets to the key press, and nothing tells us when that is.
            await Task.Delay(700);
            // Leave the clipboard alone if something else was copied in the meantime.
            if (Win32.GetClipboardSequenceNumber() == ours) await ClipboardAccess.RestoreAsync(saved);
            return true;
        }
        finally { OneAtATime.Release(); }
    }

    /// <summary>Presses Ctrl+Z in the window. Returns false when it is not in front.</summary>
    public static async Task<bool> UndoAsync(nint window)
    {
        await OneAtATime.WaitAsync();
        try
        {
            for (var waited = 0; Win32.GetForegroundWindow() != window; waited += 20)
            {
                if (waited >= 600) return false;
                await Task.Delay(20);
            }
            await ReleaseModifiersAsync();
            Win32.SendKeys((Win32.VK_CONTROL, false), ('Z', false), ('Z', true), (Win32.VK_CONTROL, true));
            return true;
        }
        finally { OneAtATime.Release(); }
    }

    /// <summary>The shortcut's own keys are often still down, and would turn Ctrl+C into Ctrl+Shift+C.</summary>
    private static async Task ReleaseModifiersAsync()
    {
        static int[] Held() => [.. Modifiers.Where(k => Win32.GetAsyncKeyState(k) < 0)];
        for (var waited = 0; waited < 500 && Held().Length > 0; waited += 15) await Task.Delay(15);
        var held = Held();
        if (held.Length > 0) Win32.SendKeys([.. held.Select(k => (k, true))]);
    }
}
