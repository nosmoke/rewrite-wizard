using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RewriteWizard.Core;

namespace RewriteWizard.Windows;

/// <summary>A box that records the key combination pressed in it.</summary>
public sealed class ShortcutBox : TextBox
{
    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(nameof(Shortcut), typeof(string),
        typeof(ShortcutBox), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((ShortcutBox)d).ShowValue()));

    public string Shortcut
    {
        get => (string)GetValue(ShortcutProperty);
        set => SetValue(ShortcutProperty, value);
    }

    /// <summary>Why the last combination was refused, or null.</summary>
    public event Action<string?>? Checked;

    public ShortcutBox()
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        UiLanguage.FollowText(this);
        ToolTip = Tr("Click here, then press the keys. Backspace clears it.");
        ShowValue();
        // Our own shortcuts would otherwise fire and never reach this box.
        GotKeyboardFocus += (_, _) =>
        {
            (Application.Current as App)?.SuspendHotkeys();
            Text = Tr("Press the keys…");
        };
        LostKeyboardFocus += (_, _) =>
        {
            (Application.Current as App)?.ResumeHotkeys();
            ShowValue();
        };
    }

    private void ShowValue() => Text = string.IsNullOrEmpty(Shortcut) ? Tr("None") : Shortcut;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        var held = Keyboard.Modifiers;
        if (key == Key.Tab && (held & ~ModifierKeys.Shift) == 0) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        if (key is Key.Back or Key.Delete && held == ModifierKeys.None)
        {
            Shortcut = "";
            ShowValue();
            Checked?.Invoke(null);
            return;
        }
        // ModifierKeys and ShortcutModifiers use the same values as Windows.
        var pressed = new Core.Shortcut((ShortcutModifiers)(int)held, KeyInterop.VirtualKeyFromKey(key));
        if (pressed.Problem is null) Shortcut = pressed.ToString();
        ShowValue();
        Checked?.Invoke(pressed.Problem);
    }
}
