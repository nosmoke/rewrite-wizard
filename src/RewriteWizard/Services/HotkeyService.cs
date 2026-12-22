using System.Windows.Interop;
using RewriteWizard.Core;
using RewriteWizard.Native;

namespace RewriteWizard.Services;

/// <summary>System-wide shortcuts. Windows reserves them for us, so the app underneath never sees the key press.</summary>
internal sealed class HotkeyService : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _handlers = [];

    public HotkeyService(HwndSource source)
    {
        _source = source;
        _source.AddHook(OnMessage);
    }

    /// <summary>Replaces all shortcuts. Returns those that Windows refused, usually because another app has them.</summary>
    public List<string> Register(IEnumerable<(string Name, string Shortcut, Action Run)> items)
    {
        Clear();
        var refused = new List<string>();
        foreach (var (name, text, run) in items)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var id = _handlers.Count + 1;
            if (Shortcut.TryParse(text, out var shortcut)
                && Win32.RegisterHotKey(_source.Handle, id, (uint)shortcut!.Modifiers | Win32.MOD_NOREPEAT, (uint)shortcut.VirtualKey))
                _handlers[id] = run;
            else refused.Add($"{name} ({text})");
        }
        return refused;
    }

    public void Clear()
    {
        foreach (var id in _handlers.Keys) Win32.UnregisterHotKey(_source.Handle, id);
        _handlers.Clear();
    }

    private nint OnMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != Win32.WM_HOTKEY || !_handlers.TryGetValue((int)wParam, out var run)) return 0;
        handled = true;
        _source.Dispatcher.BeginInvoke(run);
        return 0;
    }

    public void Dispose()
    {
        Clear();
        _source.RemoveHook(OnMessage);
    }
}
