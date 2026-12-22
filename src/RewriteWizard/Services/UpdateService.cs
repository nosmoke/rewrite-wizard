using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace RewriteWizard.Services;

/// <summary>Finds new versions among the GitHub releases and installs them.</summary>
internal sealed class UpdateService
{
    public const string Repository = "https://github.com/nosmoke/rewrite-wizard";

    // Not GithubSource, which uses api.github.com. That allows 60 requests per hour for everyone who shares an internet address.
    private readonly UpdateManager _manager = new(new SimpleWebSource(Repository + "/releases/latest/download/"));

    public static string CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

    /// <summary>False for a copy that was not put there by the setup file, such as a development build.</summary>
    public bool CanUpdate => _manager.IsInstalled;

    public Task<UpdateInfo?> CheckAsync() => _manager.CheckForUpdatesAsync();

    public async Task InstallAsync(UpdateInfo update, Action<int> progress)
    {
        await _manager.DownloadUpdatesAsync(update, progress);
        _manager.ApplyUpdatesAndRestart(update);
    }
}
