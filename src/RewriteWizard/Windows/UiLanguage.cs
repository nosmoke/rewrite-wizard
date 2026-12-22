using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using RewriteWizard.Core;

namespace RewriteWizard.Windows;

/// <summary>Turns a window into the app's language. The layout files hold the English texts.</summary>
internal static class UiLanguage
{
    private static readonly DependencyProperty[] Shown =
    [
        Window.TitleProperty, TextBlock.TextProperty, Run.TextProperty, ContentControl.ContentProperty, HeaderedContentControl.HeaderProperty,
        FrameworkElement.ToolTipProperty, AutomationProperties.NameProperty,
    ];

    /// <summary>Call this right after InitializeComponent, before the window holds any text of the user's.</summary>
    public static void Apply(Window window)
    {
        if (!Texts.IsHebrew) return;
        window.FlowDirection = FlowDirection.RightToLeft;
        Translate(window);
    }

    private static void Translate(DependencyObject item)
    {
        foreach (var property in Shown)
        {
            if (item.ReadLocalValue(property) is string english && english.Length > 0) item.SetValue(property, Tr(english));
        }
        foreach (var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>().ToList()) Translate(child);
    }

    /// <summary>Hebrew text runs from the right and English from the left. An empty box follows the app's language.</summary>
    public static void FollowText(TextBox box)
    {
        void Turn() => box.FlowDirection = (box.Text.Any(char.IsLetter) ? TextTools.IsRightToLeft(box.Text) : Texts.IsHebrew)
            ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        box.TextChanged += (_, _) => Turn();
        Turn();
    }
}
