using System.Windows;
using System.Windows.Interop;
using RewriteWizard.Native;

namespace RewriteWizard.Windows;

/// <summary>A small notice near the pointer that never takes focus from the app being edited.</summary>
public partial class BusyWindow : Window
{
    public BusyWindow(string name, Action cancel)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        Label.Text = name + "…";
        Cancel.Click += (_, _) => cancel();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            WindowTools.NeverActivate(handle);
            WindowTools.RoundCorners(handle);
        };
        ContentRendered += (_, _) =>
        {
            WindowTools.PlaceAtPointer(this);
            Opacity = 1;
        };
    }
}
