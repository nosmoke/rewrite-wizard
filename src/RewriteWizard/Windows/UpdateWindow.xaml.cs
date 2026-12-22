using System.Windows;
using System.Windows.Controls;
using RewriteWizard.Services;

namespace RewriteWizard.Windows;

public partial class UpdateWindow : Window
{
    public event Action? Skipped;

    public UpdateWindow(string version, string notes, Func<Action<int>, Task> install)
    {
        InitializeComponent();
        Heading.Text = $"Version {version} is ready";
        Status.Text = $"You have version {UpdateService.CurrentVersion}.";
        foreach (var line in notes.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var text = line.TrimStart('#', '-', '*', ' ').Replace("**", "").Replace("`", "");
            Notes.Children.Add(line[0] == '#'
                ? new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new(0, 10, 0, 4) }
                : new TextBlock { Text = line[0] is '-' or '*' ? "•  " + text : text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 4) });
        }
        Later.Click += (_, _) => Close();
        Skip.Click += (_, _) =>
        {
            Skipped?.Invoke();
            Close();
        };
        Install.Click += async (_, _) =>
        {
            Install.IsEnabled = Later.IsEnabled = Skip.IsEnabled = false;
            try { await install(percent => Dispatcher.BeginInvoke(() => Status.Text = $"Downloading… {percent}%")); }
            catch (Exception)
            {
                Status.Text = "The update could not be installed. Check your internet connection and try again.";
                Install.IsEnabled = Later.IsEnabled = Skip.IsEnabled = true;
            }
        };
    }
}
