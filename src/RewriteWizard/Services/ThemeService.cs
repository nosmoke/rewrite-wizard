using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using RewriteWizard.Core;

namespace RewriteWizard.Services;

/// <summary>Switches every window between light and dark, and gives the Windows controls the app's own colors.</summary>
internal static class ThemeService
{
    // Names from the WPF Fluent theme. A changed name does no harm: that part keeps the Windows accent color.
    private static readonly string[] Accent =
    [
        "AccentButtonBackground", "AccentFillColorDefaultBrush", "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundStrokeChecked",
        "ComboBoxBorderBrushFocused", "ComboBoxItemPillFillBrush", "ProgressBarForeground", "RadioButtonOuterEllipseCheckedFill",
        "RadioButtonOuterEllipseCheckedStroke", "TextControlBorderBrushFocused", "TextControlSelectionHighlightColor",
    ];
    private static readonly string[] AccentHover =
    [
        "AccentButtonBackgroundPointerOver", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
        "RadioButtonCheckOuterEllipseCheckedFillPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver",
    ];
    private static readonly string[] AccentPressed =
    [
        "AccentButtonBackgroundPressed", "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeCheckedPressed",
        "RadioButtonCheckOuterEllipseCheckedFillPressed", "RadioButtonCheckOuterEllipseCheckedStrokePressed",
    ];
    private static readonly string[] OnAccent =
    [
        "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "CheckBoxCheckGlyphForeground",
        "RadioButtonCheckGlyphFill", "TextOnAccentFillColorPrimaryBrush",
    ];

    private static ThemeChoice _choice;
    private static bool _listening;

    public static void Use(ThemeChoice choice)
    {
        _choice = choice;
        if (!_listening)
        {
            _listening = true;
            // Windows can switch between light and dark, or to a contrast theme, while the app runs.
            SystemEvents.UserPreferenceChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(SetColors);
        }
        Application.Current.ThemeMode = choice switch
        {
            ThemeChoice.Light => ThemeMode.Light,
            ThemeChoice.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
        SetColors();
    }

    public static bool IsDark => _choice == ThemeChoice.Dark || (_choice == ThemeChoice.SameAsWindows && WindowsIsDark());

    private static bool WindowsIsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    private static void SetColors()
    {
        var dark = IsDark;
        var contrast = SystemParameters.HighContrast;
        void Own(string name, string light, string darkColor, Color highContrast) =>
            Application.Current.Resources[name] = Brush(contrast ? highContrast : Parse(dark ? darkColor : light));

        Own("WizardBackground", "#F4F2F1", "#201E1D", SystemColors.WindowColor);
        Own("WizardCard", "#FFFFFF", "#2B2827", SystemColors.WindowColor);
        Own("WizardLine", "#E4DFDC", "#3B3735", SystemColors.WindowTextColor);
        Own("WizardHover", "#E8E3E0", "#393534", SystemColors.WindowColor);
        Own("WizardText", "#1F1B19", "#F5F1EF", SystemColors.WindowTextColor);
        Own("WizardDim", "#625B57", "#B8AFAA", SystemColors.WindowTextColor);
        Own("WizardAccent", "#C2331A", "#FF9A80", SystemColors.HighlightColor);
        Own("WizardOnAccent", "#FFFFFF", "#3A0D03", SystemColors.HighlightTextColor);
        Own("WizardAdded", "#D8F0DC", "#1F4A2B", SystemColors.WindowColor);
        Own("WizardAddedText", "#0B5A22", "#B5F0C2", SystemColors.WindowTextColor);
        Own("WizardRemovedText", "#A3261A", "#FFA79A", SystemColors.WindowTextColor);
        Own("ChatGptButtonBack", "#000000", "#FFFFFF", SystemColors.WindowTextColor);
        Own("ChatGptButtonText", "#FFFFFF", "#000000", SystemColors.WindowColor);

        // A contrast theme brings its own colors, which must win.
        var accent = Parse(dark ? "#FF9A80" : "#C2331A");
        var on = Parse(dark ? "#3A0D03" : "#FFFFFF");
        Override(Accent, Brush(accent));
        Override(AccentHover, Brush(accent, 0.9));
        Override(AccentPressed, Brush(accent, 0.8));
        Override(OnAccent, Brush(on));

        void Override(string[] names, Brush brush)
        {
            foreach (var name in names)
            {
                if (contrast) Application.Current.Resources.Remove(name);
                else Application.Current.Resources[name] = brush;
            }
        }
    }

    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    private static SolidColorBrush Brush(Color color, double opacity = 1)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}
