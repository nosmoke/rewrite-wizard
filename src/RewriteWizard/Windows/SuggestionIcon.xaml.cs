using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using RewriteWizard.Core;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

/// <summary>The icon at the corner of a text box, with its list. Clicking either never takes the focus from the text box.</summary>
public partial class SuggestionIcon : Window
{
    private readonly SuggestionService _service;
    private readonly Action _openSettings;
    private SuggestionPanel? _panel;
    private SuggestionView? _view;
    private bool _turning;

    internal SuggestionIcon(SuggestionService service, Action openSettings)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        (_service, _openSettings) = (service, openSettings);
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/icon.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(f => f.PixelWidth);
        SourceInitialized += (_, _) => WindowTools.NeverActivate(new WindowInteropHelper(this).Handle);
        Open.Click += (_, _) =>
        {
            if (_panel is null) ShowPanel();
            else ClosePanel();
        };
        Closed += (_, _) => ClosePanel();
    }

    /// <summary>Shows the state of a text box, or hides everything.</summary>
    internal void Show(SuggestionView? view)
    {
        if (view is null || view.Box.IsEmpty || !(view.Box is { Width: >= 120, Height: >= 18 }))
        {
            _view = null;
            ClosePanel();
            if (IsVisible) Hide();
            return;
        }
        _view = view;
        var text = view.Problem is not null ? Tr("Suggestions are paused") : view.Items.Count > 0 ? SuggestionPanel.CountText(view.Items.Count)
            : view.Checking ? Tr("Checking…") : view.CanCheckAll ? Tr("Click to check this text") : Tr("No suggestions");
        ToolTip = text;
        AutomationProperties.SetName(Open, text);

        Badge.Visibility = view.Problem is not null || view.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Badge.SetResourceReference(Border.BackgroundProperty, view.Problem is null ? "WizardAccent" : "WizardDim");
        Count.SetResourceReference(TextBlock.ForegroundProperty, view.Problem is null ? "WizardOnAccent" : "WizardBackground");
        Count.Text = view.Problem is not null ? "!" : view.Items.Count > 99 ? "99+" : view.Items.Count.ToString();
        Busy.Visibility = view.Checking ? Visibility.Visible : Visibility.Collapsed;
        if (view.Checking != _turning)
        {
            _turning = view.Checking;
            Turn.BeginAnimation(RotateTransform.AngleProperty,
                _turning && SystemParameters.ClientAreaAnimation ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }

        if (!IsVisible) Show();
        var (right, bottom) = Corner(view);
        WindowTools.PlaceByCorner(this, right, bottom);
        _panel?.Show(view, right, bottom);
    }

    /// <summary>The bottom right of the part of the text box that can be seen, a little inside it and clear of a scroll bar.</summary>
    private static (int Right, int Bottom) Corner(SuggestionView view)
    {
        var box = view.Box;
        box.Intersect(WindowTools.AreaOf(view.Window));
        if (box.IsEmpty) box = view.Box;
        // In a box of one line, the icon sits in the middle.
        var bottom = box.Height < 60 ? box.Top + box.Height / 2 + 20 * WindowTools.ScaleAt(view.Window) : box.Bottom - 6;
        return ((int)(box.Right - 22), (int)bottom);
    }

    private void ShowPanel()
    {
        if (_view is not { } view) return;
        _panel = new SuggestionPanel(_service, () =>
        {
            ClosePanel();
            _openSettings();
        });
        _panel.Show();
        var (right, bottom) = Corner(view);
        _panel.Show(view, right, bottom);
    }

    private void ClosePanel()
    {
        _panel?.Close();
        _panel = null;
    }
}
