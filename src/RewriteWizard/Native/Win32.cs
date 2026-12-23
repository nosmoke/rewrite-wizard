using System.Runtime.InteropServices;
using System.Text;

namespace RewriteWizard.Native;

internal static partial class Win32
{
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_NOREPEAT = 0x4000;
    public const uint CF_UNICODETEXT = 13;
    public const int VK_CONTROL = 0x11, VK_SHIFT = 0x10, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_INSERT = 0x2D;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint window, int id);

    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] public static partial uint GetMessagePos();
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Point point);

    public const int WH_MOUSE_LL = 14, WM_QUIT = 0x12, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    public const uint GA_ROOT = 2;
    public delegate nint HookProc(int code, nint message, nint data);
    [StructLayout(LayoutKind.Sequential)] public struct Message { public nint Window; public uint Id; public nint WParam, LParam; public uint Time; public Point At; public uint Private; }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    public static partial nint SetWindowsHookEx(int kind, HookProc callback, nint module, uint thread);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] public static partial nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")] public static partial int GetMessage(out Message message, nint window, uint first, uint last);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostThreadMessage(uint thread, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] public static partial nint WindowFromPoint(Point point);
    [LibraryImport("user32.dll")] public static partial nint GetAncestor(nint window, uint kind);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint GetModuleHandle(string? name);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenClipboard(nint owner);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseClipboard();
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EmptyClipboard();
    [LibraryImport("user32.dll")] public static partial uint EnumClipboardFormats(uint format);
    [LibraryImport("user32.dll")] public static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")] public static partial nint SetClipboardData(uint format, nint data);
    [LibraryImport("user32.dll")] public static partial uint GetClipboardSequenceNumber();
    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterClipboardFormat(string name);

    [LibraryImport("kernel32.dll")] public static partial nint GlobalAlloc(uint flags, nuint size);
    [LibraryImport("kernel32.dll")] public static partial nint GlobalLock(nint handle);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(nint handle);
    [LibraryImport("kernel32.dll")] public static partial nuint GlobalSize(nint handle);
    [LibraryImport("kernel32.dll")] public static partial nint GlobalFree(nint handle);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public KeyData Key; }

    // Padded to the size of the largest member of the native union (MOUSEINPUT).
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData { public ushort Key, Scan; public uint Flags, Time; public nint Extra; public uint Pad1, Pad2; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }

    /// <summary>How long the keyboard and mouse have been still.</summary>
    public static TimeSpan SinceLastInput()
    {
        var info = new LastInput { Size = 8 };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThreadWindows
    {
        public int Size;
        public uint Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetGUIThreadInfo")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetThreadWindows(uint thread, ref ThreadWindows info);

    /// <summary>The part of the front window that gets the keyboard, or 0.</summary>
    public static nint FocusedWindow()
    {
        var info = new ThreadWindows { Size = Marshal.SizeOf<ThreadWindows>() };
        return GetThreadWindows(0, ref info) ? info.Focus : 0;
    }

    public static string ClassName(nint window)
    {
        var name = new StringBuilder(256);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    public static bool SendKeys(params (int Key, bool Up)[] keys)
    {
        var inputs = keys.Select(k => new Input
        {
            Type = 1,
            // Insert and the Windows keys need the extended flag (1). Key up is 2.
            Key = new KeyData { Key = (ushort)k.Key, Flags = (k.Up ? 2u : 0) | (k.Key is VK_INSERT or VK_LWIN or VK_RWIN ? 1u : 0) },
        }).ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    /// <summary>Types text over the selection, whatever the keyboard layout is.</summary>
    public static bool SendText(string text)
    {
        const uint up = 2, unicode = 4;
        var inputs = text.SelectMany(c => new[] { unicode, unicode | up }.Select(flags => new Input { Type = 1, Key = new KeyData { Scan = c, Flags = flags } })).ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }
}

internal static partial class WindowTools
{
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Edges area);
    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }

    /// <summary>1 on a screen without scaling, and 1.5 at 150%.</summary>
    public static double ScaleAt(nint window) => GetDpiForWindow(window) is > 0 and var dpi ? dpi / 96.0 : 1;

    /// <summary>The place of a window on the screen, in pixels.</summary>
    public static System.Windows.Rect AreaOf(nint window) => GetWindowRect(window, out var e) && e.Right > e.Left && e.Bottom > e.Top
        ? new(e.Left, e.Top, e.Right - e.Left, e.Bottom - e.Top) : System.Windows.Rect.Empty;

    /// <summary>Puts a shown window below a part of the screen, or else above it, or else with its bottom right corner at the given place.</summary>
    public static void PlaceBeside(System.Windows.Window window, System.Windows.Rect part, int right, int bottom)
    {
        const int gap = 6;
        window.UpdateLayout();
        var height = AreaOf(new System.Windows.Interop.WindowInteropHelper(window).Handle).Height;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(right, bottom)).WorkingArea;
        PlaceByCorner(window, right, part.Bottom + gap + height <= area.Bottom ? (int)(part.Bottom + gap + height)
            : part.Top - gap - height >= area.Top ? (int)(part.Top - gap) : bottom);
    }

    /// <summary>Puts a shown window with its bottom right corner at a place in pixels, inside that screen and without activating it.</summary>
    public static void PlaceByCorner(System.Windows.Window window, int right, int bottom)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(right, bottom)).WorkingArea;
        window.UpdateLayout();
        var now = AreaOf(handle);
        if (now.IsEmpty) return;
        var x = Math.Max(area.Left, Math.Min(right, area.Right) - (int)now.Width);
        var y = Math.Max(area.Top, Math.Min(bottom, area.Bottom) - (int)now.Height);
        if ((int)now.Left != x || (int)now.Top != y) SetWindowPos(handle, 0, x, y, 0, 0, NoSize | NoZOrder | NoActivate);
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint from, uint to, [MarshalAs(UnmanagedType.Bool)] bool attach);

    private const uint NoSize = 1, NoZOrder = 4, NoActivate = 0x10;

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    /// <summary>Gives a borderless window the rounded corners and shadow of a Windows 11 menu. Windows 10 ignores it.</summary>
    public static void RoundCorners(nint window) => _ = DwmSetWindowAttribute(window, 33, 2, sizeof(int));

    /// <summary>Lets the window be clicked without taking focus from the app the user is typing in, and keeps it out of Alt+Tab.</summary>
    public static void NeverActivate(nint window) => SetWindowLongPtr(window, -20, GetWindowLongPtr(window, -20) | 0x08000000 | 0x80);

    /// <summary>Puts a shown window next to the pointer, inside the screen the pointer is on.</summary>
    public static void PlaceAtPointer(System.Windows.Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        Win32.GetCursorPos(out var point);
        // Moving to the right screen first gives the window that screen's scaling before it is measured.
        SetWindowPos(handle, 0, point.X, point.Y, 0, 0, NoSize | NoZOrder | NoActivate);
        window.UpdateLayout();
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(point.X, point.Y)).WorkingArea;
        int width = (int)(window.ActualWidth * dpi.DpiScaleX), height = (int)(window.ActualHeight * dpi.DpiScaleY);
        var x = Math.Max(area.Left, Math.Min(point.X, area.Right - width));
        var y = Math.Max(area.Top, Math.Min(point.Y + 12, area.Bottom - height));
        SetWindowPos(handle, 0, x, y, 0, 0, NoSize | NoZOrder | NoActivate);
    }

    /// <summary>Brings a window to the front, also when Windows would only flash its taskbar button.</summary>
    public static void BringToFront(nint window)
    {
        if (Win32.SetForegroundWindow(window) && Win32.GetForegroundWindow() == window) return;
        var other = Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out _);
        var mine = Win32.GetCurrentThreadId();
        if (other == 0 || other == mine || !AttachThreadInput(mine, other, true)) return;
        try { Win32.SetForegroundWindow(window); }
        finally { AttachThreadInput(mine, other, false); }
    }
}
