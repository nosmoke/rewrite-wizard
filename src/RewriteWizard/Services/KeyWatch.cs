using System.Windows.Threading;
using RewriteWizard.Native;

namespace RewriteWizard.Services;

/// <summary>
/// Notices that the user pressed any key in a window after something was pasted there. From then on, Ctrl+Z would undo the user's own
/// work and not the paste. It only knows that a key was pressed, and not which.
/// </summary>
internal sealed class KeyWatch
{
    // 1 to 6 are mouse buttons. Shift, Ctrl, Alt and the Windows keys change nothing on their own.
    private static readonly int[] Keys = [.. Enumerable.Range(8, 247).Except([0x10, 0x11, 0x12, 0x5B, 0x5C, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xFF])];

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly nint _window;

    /// <summary>True until a key is pressed in the window.</summary>
    public bool Untouched { get; private set; } = true;

    public event Action? Touched;

    /// <summary>Forgets earlier key presses. Call this right before pasting, and create the watch right after.</summary>
    public static void Forget() => Pressed();

    public KeyWatch(nint window)
    {
        _window = window;
        // The V is from the paste itself.
        if (Pressed(except: 'V')) Untouched = false;
        var end = DateTime.UtcNow.AddMinutes(5);
        _timer.Tick += (_, _) =>
        {
            var pressed = Pressed();
            if ((pressed && Win32.GetForegroundWindow() == _window) || DateTime.UtcNow > end) Stop();
        };
        if (Untouched) _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        if (!Untouched) return;
        Untouched = false;
        Touched?.Invoke();
    }

    private static bool Pressed(int except = 0)
    {
        var any = false;
        // Every key has to be asked for, because asking is also what clears it.
        foreach (var key in Keys) any |= Win32.GetAsyncKeyState(key) != 0 && key != except;
        return any;
    }
}
