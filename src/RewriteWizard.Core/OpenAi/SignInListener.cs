using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RewriteWizard.Core.OpenAi;

/// <summary>Waits on this computer for the browser to come back from the sign-in page. Reachable only from this computer.</summary>
internal sealed class SignInListener : IDisposable
{
    private const string Path = "/auth/callback";
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public SignInListener() => _listener.Start();

    private string Host => $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
    public string Address => $"http://{Host}{Path}";

    /// <summary>Returns the values the browser brought back for this attempt. Anything else that connects is turned away.</summary>
    public async Task<Dictionary<string, string>> WaitAsync(string state, CancellationToken cancel)
    {
        while (true)
        {
            using var client = await _listener.AcceptTcpClientAsync(cancel);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await using var stream = client.GetStream();
                var values = Read(await ReadHeadAsync(stream, limit.Token));
                var ours = values is not null && values.GetValueOrDefault("state") == state;
                var (status, text) = !ours ? ("404 Not Found", "Nothing here.")
                    : values!.ContainsKey("code") ? ("200 OK", Tr("Almost done. You can close this tab and go back to Rewrite Wizard."))
                    : ("200 OK", Tr("ChatGPT was not connected. You can close this tab and go back to Rewrite Wizard."));
                var page = Encoding.UTF8.GetBytes($"<!doctype html><html {(Texts.IsHebrew ? "lang=\"he\" dir=\"rtl\"" : "lang=\"en\"")}><meta charset=\"utf-8\"><title>Rewrite Wizard</title>"
                    + $"<body style=\"font:18px 'Segoe UI',sans-serif;margin:15vh auto;max-width:32em;padding:0 1em\"><h1>Rewrite Wizard</h1><p>{text}</p></body></html>");
                var head = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), limit.Token);
                await stream.WriteAsync(page, limit.Token);
                if (ours) return values!;
            }
            catch (Exception e) when (e is IOException or SocketException || e is OperationCanceledException && !cancel.IsCancellationRequested) { }
        }
    }

    private static async Task<string> ReadHeadAsync(NetworkStream stream, CancellationToken cancel)
    {
        var head = new StringBuilder();
        var buffer = new byte[4096];
        while (head.Length < 32_000 && !head.ToString().Contains("\r\n\r\n"))
        {
            var count = await stream.ReadAsync(buffer, cancel);
            if (count == 0) break;
            head.Append(Encoding.ASCII.GetString(buffer, 0, count));
        }
        return head.ToString();
    }

    private Dictionary<string, string>? Read(string head)
    {
        var lines = head.Split("\r\n");
        var request = lines[0].Split(' ');
        // The host check keeps out web pages that point their own address at this computer.
        if (request.Length != 3 || request[0] != "GET" || !lines.Any(l => l.Equals("Host: " + Host, StringComparison.OrdinalIgnoreCase))) return null;
        var target = request[1].Split('?', 2);
        if (target[0] != Path || target.Length < 2) return null;
        var values = new Dictionary<string, string>();
        foreach (var pair in target[1].Split('&'))
        {
            var parts = pair.Split('=', 2);
            values[Decode(parts[0])] = parts.Length > 1 ? Decode(parts[1]) : "";
        }
        return values;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    public void Dispose() => _listener.Dispose();
}
