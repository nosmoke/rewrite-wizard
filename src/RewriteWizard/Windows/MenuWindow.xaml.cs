using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RewriteWizard.Core;
using RewriteWizard.Native;

namespace RewriteWizard.Windows;

public partial class MenuWindow : Window
{
    public sealed record Row(string Number, WritingAction Action);

    private readonly bool _hasText;
    private bool _closing;

    /// <summary>Raised after the menu has closed.</summary>
    public event Action<WritingAction>? Chosen;

    public MenuWindow(IReadOnlyList<WritingAction> actions, string text, string assistant)
    {
        InitializeComponent();
        _hasText = !string.IsNullOrWhiteSpace(text);
        AskHint.Text = _hasText ? "Describe a change, or pick one below" : $"Ask {assistant} anything";
        List.ItemsSource = actions.Select((a, i) => new Row(i < 9 ? $"{i + 1}" : "", a)).ToList();
        if (!_hasText)
        {
            List.Visibility = Visibility.Collapsed;
            Empty.Text = $"No text is selected. You can still ask {assistant} something above.";
            Empty.Visibility = Visibility.Visible;
        }
        SourceInitialized += (_, _) => WindowTools.RoundCorners(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        ContentRendered += (_, _) =>
        {
            WindowTools.PlaceAtPointer(this);
            Opacity = 1;
            FocusStart();
        };
        Activated += (_, _) => FocusStart();
        Deactivated += (_, _) => CloseOnce();
        Closing += (_, _) => _closing = true;
        Ask.TextChanged += (_, _) =>
        {
            AskHint.Visibility = Ask.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Ask.FlowDirection = TextTools.IsRightToLeft(Ask.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        };
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem { Content: Row row }) Choose(row.Action);
        };
        PreviewKeyDown += OnKey;
        PreviewTextInput += (_, e) =>
        {
            // Typing while the list has focus starts a request.
            if (Ask.IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
            Ask.Focus();
            Ask.Text += e.Text;
            Ask.CaretIndex = Ask.Text.Length;
            e.Handled = true;
        };
    }

    private void FocusStart()
    {
        if (!_hasText || List.Items.Count == 0)
        {
            Ask.Focus();
            return;
        }
        if (Ask.Text.Length > 0) return;
        if (List.SelectedIndex < 0) List.SelectedIndex = 0;
        (List.ItemContainerGenerator.ContainerFromIndex(List.SelectedIndex) as ListBoxItem)?.Focus();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseOnce();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (Ask.IsKeyboardFocused && Ask.Text.Trim().Length > 0) Choose(DefaultActions.Ask(Ask.Text.Trim(), _hasText));
            else if (!Ask.IsKeyboardFocused && List.SelectedItem is Row row) Choose(row.Action);
            e.Handled = true;
        }
        else if (!Ask.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None && Digit(e.Key) is { } digit && digit <= List.Items.Count)
        {
            Choose(((Row)List.Items[digit - 1]).Action);
            e.Handled = true;
        }
        else if (Ask.IsKeyboardFocused && e.Key == Key.Down && _hasText && List.Items.Count > 0)
        {
            (List.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, List.SelectedIndex)) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private static int? Digit(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => null,
    };

    internal void Choose(WritingAction action)
    {
        if (_closing) return;
        CloseOnce();
        Chosen?.Invoke(action);
    }

    private void CloseOnce()
    {
        if (!_closing) Close();
    }
}
