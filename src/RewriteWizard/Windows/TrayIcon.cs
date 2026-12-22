using System.Diagnostics;
using System.Windows;
using RewriteWizard.Services;
using Forms = System.Windows.Forms;

namespace RewriteWizard.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action settings, Action checkForUpdates, Action quit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Settings", null, (_, _) => settings());
        menu.Items.Add("Check for new versions", null, (_, _) => checkForUpdates());
        menu.Items.Add("Release notes", null, (_, _) => OpenLink(UpdateService.Repository + "/releases"));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => quit());
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Rewrite Wizard", ContextMenuStrip = menu, Visible = true,
        };
        _icon.DoubleClick += (_, _) => settings();
    }

    public void Notify(string title, string text) =>
        _icon.ShowBalloonTip(6000, title, text.Length > 250 ? text[..250] + "…" : text, Forms.ToolTipIcon.None);

    public static void OpenLink(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
