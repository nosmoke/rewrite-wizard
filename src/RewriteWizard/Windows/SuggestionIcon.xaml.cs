using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
    private bool _turning, _dragging;
    /// <summary>From the pointer to the bottom right corner of the icon, in pixels, while the mouse button is down.</summary>
    private Vector? _grip;
    private Point _start;
    // Follows the pointer itself, because a window that moves along with it gets only some of its moves.
    private readonly DispatcherTimer _follow = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
    private readonly Func<string, IconPlace?> _placeIn;
    private readonly Action<string, IconPlace?> _keepPlace;

    internal SuggestionIcon(SuggestionService service, Action openSettings, Func<string, IconPlace?> placeIn, Action<string, IconPlace?> keepPlace)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        (_service, _openSettings, _placeIn, _keepPlace) = (service, openSettings, placeIn, keepPlace);
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/icon.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)
            .Frames.MaxBy(f => f.PixelWidth);
        SourceInitialized += (_, _) => WindowTools.NeverActivate(new WindowInteropHelper(this).Handle);
        Open.Click += (_, _) =>
        {
            if (_panel is null) ShowPanel();
            else ClosePanel();
        };
        Open.PreviewMouseLeftButtonDown += (_, _) =>
        {
            var area = WindowTools.AreaOf(new WindowInteropHelper(this).Handle);
            _start = Pressed();
            _grip = area.BottomRight - _start;
            _follow.Start();
        };
        _follow.Tick += (_, _) => Drag(Pointer());
        Open.PreviewMouseLeftButtonUp += (_, e) => LetGo(e);
        Open.LostMouseCapture += (_, _) =>
        {
            _follow.Stop();
            (_dragging, _grip) = (false, null);
        };
        Closed += (_, _) => ClosePanel();
    }

    private static Point Pointer()
    {
        Win32.GetCursorPos(out var point);
        return new(point.X, point.Y);
    }

    /// <summary>Where the pointer was when the button went down or up. It can have moved on since.</summary>
    private static Point Pressed()
    {
        var place = Win32.GetMessagePos();
        return new((short)(place & 0xFFFF), (short)(place >> 16));
    }

    private void Drag(Point pointer)
    {
        if (_grip is not { } grip) return;
        if (!_dragging)
        {
            // A hand that shakes a little still clicks.
            if ((pointer - _start).Length < 6 * WindowTools.ScaleAt(new WindowInteropHelper(this).Handle)) return;
            _dragging = true;
            ClosePanel();
        }
        var corner = pointer + grip;
        WindowTools.PlaceByCorner(this, (int)corner.X, (int)corner.Y);
    }

    private void LetGo(MouseButtonEventArgs e)
    {
        Drag(Pressed());
        if (!_dragging) return;
        e.Handled = true; // No click.
        if (_view is { } view)
        {
            var area = WindowTools.AreaOf(new WindowInteropHelper(this).Handle);
            _keepPlace(view.App, IconPlace.From(BoxOf(view), area.Left + area.Width / 2, area.Top + area.Height / 2, WindowTools.ScaleAt(view.Window)));
        }
        Open.ReleaseMouseCapture();
    }

    /// <summary>Shows the state of a text box, or hides everything.</summary>
    internal void Show(SuggestionView? view)
    {
        if (view is null || view.Box.IsEmpty || !(view.Box is { Width: >= 120, Height: >= 18 }))
        {
            _view = null;
            ClosePanel();
            Open.ReleaseMouseCapture();
            if (IsVisible) Hide();
            return;
        }
        _view = view;
        var text = view.Problem is not null ? Tr("Suggestions are paused") : view.Items.Count > 0 ? SuggestionPanel.CountText(view.Items.Count)
            : view.CanCheckAll && !view.Checking ? Tr("Click to check this text") : SuggestionPanel.EmptyText(view);
        ToolTip = text + "\n" + Tr("Drag to move");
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
        if (_dragging) return;
        var (right, bottom) = Corner(view);
        WindowTools.PlaceByCorner(this, right, bottom);
        _panel?.Show(view, right, bottom);
    }

    /// <summary>The part of the text box that can be seen.</summary>
    private static Box BoxOf(SuggestionView view)
    {
        var box = view.Box;
        box.Intersect(WindowTools.AreaOf(view.Window));
        if (box.IsEmpty) box = view.Box;
        return new(box.Left, box.Top, box.Right, box.Bottom);
    }

    /// <summary>Where the bottom right corner of the icon goes: where the user dragged it to, or else a little inside the corner of the box, clear of a scroll bar.</summary>
    private (int Right, int Bottom) Corner(SuggestionView view)
    {
        var box = BoxOf(view);
        var scale = WindowTools.ScaleAt(view.Window);
        if (_placeIn(view.App) is { } place)
        {
            var (x, y) = place.At(box, scale);
            var half = 20 * scale;
            return ((int)Math.Round(x + half), (int)Math.Round(y + half));
        }
        // In a box of one line, the icon sits in the middle.
        var height = box.Bottom - box.Top;
        var bottom = height < 60 ? box.Top + height / 2 + 20 * scale : box.Bottom - 6;
        return ((int)(box.Right - 22), (int)bottom);
    }

    private void ShowPanel()
    {
        if (_view is not { } view) return;
        _panel = new SuggestionPanel(_service, () =>
        {
            ClosePanel();
            _openSettings();
        }, _placeIn(view.App) is null ? null : () =>
        {
            _keepPlace(view.App, null);
            ClosePanel();
            if (_view is not null) Show(_view);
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
