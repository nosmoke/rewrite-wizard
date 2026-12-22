using System.Diagnostics;
using System.Windows;
using RewriteWizard.Services;
using Forms = System.Windows.Forms;

namespace RewriteWizard.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private string? _link;

    public TrayIcon(Action settings, Action checkForUpdates, Action whatsNew, Action quit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Settings", null, (_, _) => settings());
        menu.Items.Add("Check for new versions", null, (_, _) => checkForUpdates());
        menu.Items.Add("What's new", null, (_, _) => whatsNew());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => quit());
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Rewrite Wizard", ContextMenuStrip = menu, Visible = true,
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_link is not null) OpenLink(_link);
        };
        _icon.DoubleClick += (_, _) => settings();
    }

    /// <param name="link">Opens when the user clicks the message.</param>
    public void Notify(string title, string text, string? link = null)
    {
        _link = link;
        _icon.ShowBalloonTip(6000, title, text.Length > 250 ? text[..250] + "…" : text, Forms.ToolTipIcon.None);
    }

    public static void OpenLink(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
