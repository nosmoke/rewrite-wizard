using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RewriteWizard.DesktopTests;

/// <summary>
/// Word and WhatsApp can't be installed on the build machine. These windows run under the same program names and are built from the same
/// parts: a rich text window of Word's class, and a web page in WebView2 with the text box that WhatsApp uses.
/// </summary>
internal static class StandIn
{
    public const string Word = "winword", WhatsApp = "whatsapp.root";

    public static Process Start(string program, string folder)
    {
        var self = Environment.ProcessPath!;
        var copy = Path.Combine(Path.GetDirectoryName(self)!, program + ".exe");
        File.Copy(self, copy, overwrite: true);
        return Process.Start(new ProcessStartInfo(copy) { ArgumentList = { "--stand-in", program, folder } })!;
    }

    public static int Run(string program, string folder)
    {
        var thread = new Thread(() =>
        {
            var form = new Form { Text = program, Width = 760, Height = 460, StartPosition = FormStartPosition.Manual, Location = new(60, 60) };
            if (program == Word) ShowWord(form);
            else ShowChat(form, folder);
            form.Shown += (_, _) => form.Activate();
            Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }

    private static async void ShowChat(Form form, string folder)
    {
        var view = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(view);
        await view.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(folder, Path.GetRandomFileName())));
        view.CoreWebView2.DocumentTitleChanged += (_, _) => form.Text = view.CoreWebView2.DocumentTitle;
        view.CoreWebView2.NavigationCompleted += (_, _) => view.Focus();
        view.CoreWebView2.Navigate(new Uri(Path.Combine(AppContext.BaseDirectory, "chat.html")).AbsoluteUri);
    }

    // ---- Word ----

    private static void ShowWord(Form form)
    {
        NativeLibrary.Load("msftedit.dll");
        var kind = new WindowClass { Size = Marshal.SizeOf<WindowClass>() };
        if (!GetClassInfoEx(0, "RICHEDIT50W", ref kind)) throw new Win32Exception();
        kind.Name = "_WwG";
        kind.Instance = GetModuleHandle(null);
        kind.Style &= ~0x4000u; // Only for this program.
        if (RegisterClassEx(ref kind) == 0) throw new Win32Exception();
        nint box = 0;
        form.Load += (_, _) =>
        {
            const uint child = 0x40000000, visible = 0x10000000, scroll = 0x00200000, lines = 0x4, autoScroll = 0x40, returns = 0x1000;
            box = CreateWindowEx(0, "_WwG", "", child | visible | scroll | lines | autoScroll | returns, 0, 0, form.ClientSize.Width, form.ClientSize.Height, form.Handle, 0, kind.Instance, 0);
            if (box == 0) throw new Win32Exception();
            using var font = new Font("Segoe UI", 14);
            SendMessage(box, 0x30, font.ToHfont(), 1);
        };
        form.Activated += (_, _) => form.BeginInvoke(() => SetFocus(box));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public int Size;
        public uint Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu, Name;
        public nint SmallIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetClassInfoEx(nint instance, string name, ref WindowClass kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WindowClass kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint extra, string kind, string text, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
