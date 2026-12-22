using System.Runtime.InteropServices;

namespace RewriteWizard.Services;

internal static class ShellIcons
{
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int what, uint flags, nint first, nint second);

    /// <summary>
    /// Windows keeps a copy of every program's icon. After an update it goes on showing the old one on the taskbar and in
    /// the Start menu, until it is told that icons have changed.
    /// </summary>
    public static void Refresh() => SHChangeNotify(0x08000000 /* associations and icons changed */, 0x1000 /* wait until delivered */, 0, 0);
}
