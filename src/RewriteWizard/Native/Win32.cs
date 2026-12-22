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
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Point point);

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
}

internal static partial class WindowTools
{
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint from, uint to, [MarshalAs(UnmanagedType.Bool)] bool attach);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();

    private const uint NoSize = 1, NoZOrder = 4, NoActivate = 0x10;

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    /// <summary>Gives a borderless window the rounded corners and shadow of a Windows 11 menu. Windows 10 ignores it.</summary>
    public static void RoundCorners(nint window) => _ = DwmSetWindowAttribute(window, 33, 2, sizeof(int));

    /// <summary>Lets the window be clicked without taking focus from the app the user is typing in.</summary>
    public static void NeverActivate(nint window) => SetWindowLongPtr(window, -20, GetWindowLongPtr(window, -20) | 0x08000000);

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
        var mine = GetCurrentThreadId();
        if (other == 0 || other == mine || !AttachThreadInput(mine, other, true)) return;
        try { Win32.SetForegroundWindow(window); }
        finally { AttachThreadInput(mine, other, false); }
    }
}
