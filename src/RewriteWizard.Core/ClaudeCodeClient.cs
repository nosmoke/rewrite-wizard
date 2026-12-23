using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RewriteWizard.Core;

/// <summary>
/// Runs the user's own, unmodified Claude Code in print mode. The user signs in inside Claude Code; this app never
/// sees or stores that sign-in.
/// </summary>
public sealed partial class ClaudeCodeClient(string executable, string workFolder) : IAiClient
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]*$")]
    private static partial Regex SafeModel();

    public static string? Find()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var names = OperatingSystem.IsWindows() ? new[] { "claude.exe", "claude.cmd" } : ["claude"];
        var folders = new List<string> { Path.Combine(home, ".local", "bin") };
        folders.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
        return (from name in names
                from folder in folders
                where Path.IsPathFullyQualified(folder.Trim('"'))
                let path = Path.Combine(folder.Trim('"'), name)
                where File.Exists(path)
                select path).FirstOrDefault();
    }

    public async Task<string> CompleteAsync(AiRequest request, IProgress<string>? progress, CancellationToken cancel)
    {
        if (!SafeModel().IsMatch(request.Model)) throw new AiException(Tr("The model name in Settings is not valid."));
        // An empty folder, so that no project files or instructions are picked up.
        Directory.CreateDirectory(workFolder);
        var systemFile = Path.Combine(workFolder, $"system-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(systemFile, request.System, cancel);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(Limit);
        using var process = new Process { StartInfo = StartInfo(request, systemFile) };
        try
        {
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            // The text goes through standard input, so it never appears on a command line.
            try
            {
                await process.StandardInput.WriteAsync(request.User.AsMemory(), timeout.Token);
                process.StandardInput.Close();
            }
            catch (IOException) { /* It stopped early. The output says why. */ }
            await process.WaitForExitAsync(timeout.Token);
            return ReadResult(await output, await errors);
        }
        catch (Win32Exception e) { throw new AiException(Tr("Claude Code could not be started."), e); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new AiException(Tr("Claude Code took too long to answer. Try again.")); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            try { File.Delete(systemFile); } catch (IOException) { }
        }
    }

    private ProcessStartInfo StartInfo(AiRequest request, string systemFile)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workFolder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        foreach (var argument in new[]
        {
            "-p", "--output-format", "json", "--model", request.Model, "--effort", request.Careful ? "medium" : "low",
            "--system-prompt-file", systemFile, "--tools", "", "--safe-mode", "--strict-mcp-config",
            "--no-session-persistence",
        }) info.ArgumentList.Add(argument);
        // With one of these set, Claude Code would bill an API account in place of the subscription.
        foreach (var name in new[] { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN" }) info.Environment.Remove(name);
        return info;
    }

    public static string ReadResult(string output, string errors)
    {
        try
        {
            using var json = JsonDocument.Parse(output);
            var root = json.RootElement;
            var result = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "";
            var failed = root.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
            if (!failed && result.Trim().Length > 0) return result;
            if (new[] { "sign in", "signed in", "/login", "log in", "authenticat" }.Any(w => result.Contains(w, StringComparison.OrdinalIgnoreCase)))
                throw new AiException(Tr("Claude Code is not signed in. Open a terminal, run \"claude\" and sign in, then try again."));
            throw new AiException(result.Length > 0 ? "Claude Code: " + result : Tr("Claude Code returned an empty answer. Try again."));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            var detail = errors.Trim();
            if (detail.Contains("unknown option", StringComparison.OrdinalIgnoreCase))
                throw new AiException(Tr("Your Claude Code is too old. Run \"claude update\" in a terminal, then try again."), e);
            throw new AiException(Tr("Claude Code stopped without an answer.") + " " + detail[..Math.Min(detail.Length, 300)], e);
        }
    }
}
