using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RewriteWizard.Native;

namespace RewriteWizard.Windows;

/// <summary>Says for a few seconds what a one-key fix changed. It never takes focus from the app being edited.</summary>
public partial class DoneWindow : Window
{
    /// <param name="see">Null when nothing changed, so that there is nothing to see or undo.</param>
    public DoneWindow(string text, Action? see, Action? undo)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        Label.Text = text;
        See.Visibility = see is null ? Visibility.Collapsed : Visibility.Visible;
        Undo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
        See.Click += (_, _) =>
        {
            Close();
            see?.Invoke();
        };
        Undo.Click += (_, _) =>
        {
            Close();
            undo?.Invoke();
        };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            WindowTools.NeverActivate(handle);
            WindowTools.RoundCorners(handle);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(see is null ? 2.5 : 7) };
        timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => timer.Stop();
        MouseLeave += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
        ContentRendered += (_, _) =>
        {
            WindowTools.PlaceAtPointer(this);
            Opacity = 1;
            timer.Start();
        };
    }
}
