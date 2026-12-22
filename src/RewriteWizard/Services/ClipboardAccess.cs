using System.Runtime.InteropServices;
using RewriteWizard.Core;
using RewriteWizard.Native;

namespace RewriteWizard.Services;

/// <summary>
/// Reads and restores the clipboard as raw data, so that images, files and formatted text come back exactly as they were.
/// </summary>
internal static class ClipboardAccess
{
    // These hold drawing handles and not memory. Windows recreates the bitmap from the DIB copy next to it.
    private static readonly HashSet<uint> HandleFormats = [2, 3, 9, 14, 0x80, 0x82, 0x83, 0x8E];

    private static readonly uint HtmlFormat = Win32.RegisterClipboardFormat("HTML Format");

    public sealed record Snapshot(IReadOnlyList<(uint Format, byte[] Data)> Items);

    public static async Task<Snapshot> SaveAsync()
    {
        await OpenAsync();
        try
        {
            var items = new List<(uint, byte[])>();
            for (var format = Win32.EnumClipboardFormats(0); format != 0; format = Win32.EnumClipboardFormats(format))
            {
                if (!HandleFormats.Contains(format) && Read(format) is { } data) items.Add((format, data));
            }
            return new Snapshot(items);
        }
        finally { Win32.CloseClipboard(); }
    }

    public static async Task RestoreAsync(Snapshot snapshot)
    {
        await OpenAsync();
        try
        {
            Win32.EmptyClipboard();
            foreach (var (format, data) in snapshot.Items) Write(format, data);
            if (snapshot.Items.Count > 0) KeepOutOfHistory();
        }
        finally { Win32.CloseClipboard(); }
    }

    public static async Task<(string Text, byte[]? Html)> ReadTextAsync()
    {
        await OpenAsync();
        try
        {
            var data = Read(Win32.CF_UNICODETEXT);
            if (data is null) return ("", null);
            var text = MemoryMarshal.Cast<byte, char>(data);
            var end = text.IndexOf('\0');
            return (new string(end < 0 ? text : text[..end]), Read(HtmlFormat));
        }
        finally { Win32.CloseClipboard(); }
    }

    public static async Task WriteTextAsync(Answer answer, bool temporary)
    {
        await OpenAsync();
        try
        {
            Win32.EmptyClipboard();
            Write(Win32.CF_UNICODETEXT, MemoryMarshal.AsBytes((answer.Text + "\0").AsSpan()).ToArray());
            if (answer.Html is not null) Write(HtmlFormat, answer.Html);
            if (temporary) KeepOutOfHistory();
        }
        finally { Win32.CloseClipboard(); }
    }

    private static void KeepOutOfHistory()
    {
        foreach (var name in new[] { "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
            Write(Win32.RegisterClipboardFormat(name), new byte[4]);
    }

    private static async Task OpenAsync()
    {
        // Another app can hold the clipboard for a moment.
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (Win32.OpenClipboard(App.MessageWindow)) return;
            await Task.Delay(25);
        }
        throw new InvalidOperationException(Tr("Another app is using the clipboard. Try again."));
    }

    private static unsafe byte[]? Read(uint format)
    {
        var handle = Win32.GetClipboardData(format);
        if (handle == 0) return null;
        var size = Win32.GlobalSize(handle);
        if (size is 0 or > int.MaxValue) return null;
        var pointer = Win32.GlobalLock(handle);
        if (pointer == 0) return null;
        try { return new ReadOnlySpan<byte>((void*)pointer, (int)size).ToArray(); }
        finally { Win32.GlobalUnlock(handle); }
    }

    private static unsafe void Write(uint format, byte[] data)
    {
        const uint moveable = 2;
        var handle = Win32.GlobalAlloc(moveable, (nuint)data.Length);
        if (handle == 0) return;
        var pointer = Win32.GlobalLock(handle);
        data.CopyTo(new Span<byte>((void*)pointer, data.Length));
        Win32.GlobalUnlock(handle);
        // Windows owns the memory once this succeeds.
        if (Win32.SetClipboardData(format, handle) == 0) Win32.GlobalFree(handle);
    }
}
