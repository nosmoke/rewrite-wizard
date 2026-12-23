using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using RewriteWizard.Core;
using RewriteWizard.Native;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

/// <summary>The list that opens from the icon. Each suggestion can be accepted or dismissed.</summary>
public partial class SuggestionPanel : Window
{
    private readonly SuggestionService _service;
    private IReadOnlyList<Suggestion>? _shown;

    /// <param name="putBack">Null when the icon is in its usual corner.</param>
    internal SuggestionPanel(SuggestionService service, Action openSettings, Action? putBack)
    {
        InitializeComponent();
        UiLanguage.Apply(this);
        _service = service;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            WindowTools.NeverActivate(handle);
            WindowTools.RoundCorners(handle);
        };
        PutBack.Visibility = putBack is null ? Visibility.Collapsed : Visibility.Visible;
        PutBack.Click += (_, _) => putBack?.Invoke();
        Settings.Click += (_, _) => openSettings();
        CheckAll.Click += (_, _) => _service.CheckAll();
        All.Click += (_, _) => _service.Accept([.. _shown ?? []]);
    }

    internal static string CountText(int count) => count == 1 ? Tr("1 suggestion") : Tr("{0} suggestions", count);

    /// <summary>What to say when there are no suggestions, so that a text that wasn't checked never looks like one without mistakes.</summary>
    internal static string EmptyText(SuggestionView view) => view.Checking ? Tr("Checking…") : view.WasChecked ? Tr("Checked, no suggestions") : Tr("Not checked yet");

    /// <param name="right">The bottom right corner of the icon, for when the list has no room beside the text box.</param>
    internal void Show(SuggestionView view, int right, int bottom)
    {
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = view.Items.Count > 0 ? CountText(view.Items.Count) : EmptyText(view);
        var note = view.Problem ?? (view.Items.Count == 0 && !view.Checking ? Tr("What you write or change here is checked when you pause.") : null);
        Note.Text = note ?? "";
        Note.Visibility = When(note is not null);
        CheckAll.Visibility = When(view.CanCheckAll && !view.Checking);
        All.Visibility = When(view.Items.Count > 1);
        Scroller.Visibility = When(view.Items.Count > 0);
        if (_shown is null || !_shown.SequenceEqual(view.Items))
        {
            _shown = view.Items;
            Rows.Children.Clear();
            foreach (var suggestion in view.Items) Rows.Children.Add(Row(suggestion));
        }
        // Beside the text box, so that the text stays in view.
        WindowTools.PlaceBeside(this, view.Box, right, bottom - (int)(46 * WindowTools.ScaleAt(view.Window)));
        Opacity = 1;
    }

    private Border Row(Suggestion suggestion)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.FlowDirection = TextTools.IsRightToLeft(suggestion.New) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var old = new Run(suggestion.Old) { TextDecorations = TextDecorations.Strikethrough };
        old.SetResourceReference(TextElement.ForegroundProperty, "WizardRemovedText");
        var now = new Run(suggestion.New) { FontWeight = FontWeights.SemiBold };
        now.SetResourceReference(TextElement.ForegroundProperty, "WizardAddedText");
        text.Inlines.Add(old);
        text.Inlines.Add("  ");
        text.Inlines.Add(now);

        var accept = new Button { Content = Tr("Accept"), Focusable = false, Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(accept, Tr("Accept: {0}", suggestion.New));
        accept.Click += (_, _) => _service.Accept(suggestion);
        var dismiss = new Button
        {
            Content = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Focusable = false, Margin = new(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = Tr("Dismiss"),
        };
        AutomationProperties.SetName(dismiss, Tr("Dismiss: {0}", suggestion.New));
        dismiss.Click += (_, _) => _service.Dismiss(suggestion);
        DockPanel.SetDock(dismiss, Dock.Right);
        DockPanel.SetDock(accept, Dock.Right);
        var card = new Border { Child = new DockPanel { Children = { dismiss, accept, text } }, Padding = new(10, 8, 8, 8), Margin = new(0, 0, 0, 6) };
        card.SetResourceReference(StyleProperty, "Card");
        return card;
    }
}
