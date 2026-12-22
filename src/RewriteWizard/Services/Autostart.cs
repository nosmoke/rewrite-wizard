using Microsoft.Win32;

namespace RewriteWizard.Services;

internal static class Autostart
{
    private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "RewriteWizard";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Path);
            return key?.GetValue(Name) is not null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Path);
            if (value) key.SetValue(Name, $"\"{Environment.ProcessPath}\" --background");
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
