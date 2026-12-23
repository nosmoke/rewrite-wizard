using RewriteWizard.Native;

namespace RewriteWizard.Services;

/// <summary>
/// Notices Ctrl + right-click in the window the user works in, and keeps that click from the app underneath, so that the selection
/// stays and no second menu opens. Every other click passes through.
/// </summary>
internal sealed class MouseService(Action clicked) : IDisposable
{
    // In File Explorer and on the desktop, people hold Ctrl to select several files and then right-click them.
    private static readonly HashSet<string> Files = ["CabinetWClass", "Progman", "WorkerW", "Shell_TrayWnd"];

    private Win32.HookProc? _callback; // Windows holds a pointer to it, so it has to stay alive.
    private Thread? _thread;
    private uint _threadId;
    private bool _ours;

    public void Use(bool on)
    {
        if (on == (_thread is not null)) return;
        if (!on)
        {
            Dispose();
            return;
        }
        using var ready = new ManualResetEventSlim();
        // Windows waits for the answer to every mouse event. On its own thread, a busy window of ours can't slow the pointer down.
        _thread = new Thread(() =>
        {
            _threadId = Win32.GetCurrentThreadId();
            _callback = OnMouse;
            var hook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _callback, Win32.GetModuleHandle(null), 0);
            Win32.PeekMessage(out _, 0, 0, 0, 0); // Gives the thread the queue that the message to stop goes to.
            ready.Set();
            while (Win32.GetMessage(out _, 0, 0, 0) > 0) { }
            if (hook != 0) Win32.UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "Mouse" };
        _thread.Start();
        ready.Wait();
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message == Win32.WM_RBUTTONDOWN && IsOurs(data))
        {
            _ours = true;
            return 1;
        }
        if (code >= 0 && message == Win32.WM_RBUTTONUP && _ours)
        {
            _ours = false;
            clicked();
            return 1;
        }
        return Win32.CallNextHookEx(0, code, message, data);
    }

    private static unsafe bool IsOurs(nint data)
    {
        static bool Down(int key) => Win32.GetAsyncKeyState(key) < 0;
        if (!Down(Win32.VK_CONTROL) || Down(Win32.VK_SHIFT) || Down(Win32.VK_MENU) || Down(Win32.VK_LWIN) || Down(Win32.VK_RWIN)) return false;
        // The text is read from the window in front, so a click on another window is not for us.
        var front = Win32.GetForegroundWindow();
        if (front == 0 || Win32.GetAncestor(Win32.WindowFromPoint(*(Win32.Point*)data), Win32.GA_ROOT) != front) return false;
        Win32.GetWindowThreadProcessId(front, out var process);
        return process != Environment.ProcessId && !Files.Contains(Win32.ClassName(front));
    }

    public void Dispose()
    {
        if (_thread is null) return;
        Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, 0, 0);
        _thread.Join(1000);
        _thread = null;
        _ours = false;
    }
}
