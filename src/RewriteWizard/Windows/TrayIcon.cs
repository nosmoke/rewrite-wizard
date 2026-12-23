using System.Diagnostics;
using System.Windows;
using RewriteWizard.Core;
using RewriteWizard.Services;
using Forms = System.Windows.Forms;

namespace RewriteWizard.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Action _settings, _checkForUpdates, _whatsNew, _lastChange, _quit;
    private string? _link;

    public TrayIcon(Action settings, Action checkForUpdates, Action whatsNew, Action lastChange, Action quit)
    {
        (_settings, _checkForUpdates, _whatsNew, _lastChange, _quit) = (settings, checkForUpdates, whatsNew, lastChange, quit);
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Rewrite Wizard", Visible = true,
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_link is not null) OpenLink(_link);
        };
        _icon.DoubleClick += (_, _) => settings();
    }

    /// <summary>Builds the menu in the app's current language.</summary>
    public void ShowMenu()
    {
        var menu = new Forms.ContextMenuStrip { RightToLeft = Texts.IsHebrew ? Forms.RightToLeft.Yes : Forms.RightToLeft.No };
        menu.Items.Add(Tr("Last change"), null, (_, _) => _lastChange());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Tr("Settings"), null, (_, _) => _settings());
        menu.Items.Add(Tr("Check for new versions"), null, (_, _) => _checkForUpdates());
        menu.Items.Add(Tr("What's new"), null, (_, _) => _whatsNew());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Tr("Quit"), null, (_, _) => _quit());
        var old = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    /// <param name="link">Opens when the user clicks the message.</param>
    public void Notify(string title, string text, string? link = null)
    {
        _link = link;
        // Keeps the order of a Hebrew sentence that starts with an English name.
        if (Texts.IsHebrew) (title, text) = ("\u200F" + title, "\u200F" + text);
        _icon.ShowBalloonTip(6000, title, text.Length > 250 ? text[..250] + "…" : text, Forms.ToolTipIcon.None);
    }

    public static void OpenLink(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
