using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RewriteWizard.Tests;

/// <summary>A stand-in for OpenAI's sign-in and API on this computer. It checks what OpenAI's documentation asks of an app.</summary>
public sealed class FakeOpenAi : IDisposable
{
    public const string ClientId = "oaiapp_test";
    private readonly HttpListener _server = new();
    private readonly RSA _key = RSA.Create(2048);
    private Dictionary<string, string> _asked = [];
    private int _tokens;

    public string Address { get; }
    /// <summary>Every request, as "path: body or query".</summary>
    public ConcurrentQueue<string> Seen { get; } = new();
    public string Refresh { get; private set; } = "";
    public string Access { get; private set; } = "";

    // What the tests change.
    public string Subject = "user-1", Scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    public string? Nonce, Audience, SignInError, RefreshError, CallbackIssuer;
    public int Lifetime = 3600, ApiStatus = 200;
    public bool WrongKey, RejectReasoning, RevokeFails;
    public string? ApiBody;

    public FakeOpenAi()
    {
        for (var attempt = 0; ; attempt++)
        {
            Address = $"http://127.0.0.1:{Random.Shared.Next(20000, 48000)}";
            _server.Prefixes.Clear();
            _server.Prefixes.Add(Address + "/");
            try { _server.Start(); break; }
            catch (HttpListenerException) when (attempt < 10) { _server = new(); }
        }
        _ = Task.Run(async () =>
        {
            while (_server.IsListening)
            {
                try { var context = await _server.GetContextAsync(); _ = Task.Run(() => Answer(context)); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            }
        });
    }

    public int Count(string path) => Seen.Count(s => s.StartsWith(path + ":"));

    private void Answer(HttpListenerContext context)
    {
        var path = context.Request.Url!.AbsolutePath;
        var body = new StreamReader(context.Request.InputStream, Encoding.UTF8).ReadToEnd();
        Seen.Enqueue($"{path}: {(body.Length > 0 ? body : context.Request.Url.Query)}");
        var (status, type, reply) = (200, "application/json", "");
        switch (path)
        {
            case "/authorize":
                _asked = Values(context.Request.Url.Query.TrimStart('?'));
                context.Response.Redirect(_asked["redirect_uri"] + $"?state={_asked["state"]}&iss={Uri.EscapeDataString(CallbackIssuer ?? Address)}&"
                    + (SignInError is null ? $"code=the-code&client_id={ClientId}" : "error=" + SignInError));
                context.Response.Close();
                return;
            case "/token":
                (status, reply) = Token(Values(body));
                break;
            case "/.well-known/openid-configuration":
                reply = JsonSerializer.Serialize(new { issuer = Address, jwks_uri = Address + "/keys", revocation_endpoint = Address + "/revoke" });
                break;
            case "/keys":
                var key = _key.ExportParameters(false);
                reply = JsonSerializer.Serialize(new { keys = new[] { new { kty = "RSA", kid = "k1", alg = "RS256", n = Encode(key.Modulus!), e = Encode(key.Exponent!) } } });
                break;
            case "/revoke":
                status = RevokeFails ? 500 : 200;
                break;
            case "/v1/models" or "/v1/responses" when context.Request.Headers["Authorization"] is var sent && sent != "Bearer " + Access && sent != "Bearer sk-test":
                (status, reply) = (401, """{"detail":"expired"}""");
                break;
            case "/v1/models":
                reply = """{"models":[{"slug":"hidden","display_name":"Hidden","visibility":"hide"},{"slug":"gpt-6.2-sol","display_name":"GPT-6.2 Sol","visibility":"list"},{"slug":"gpt-6-luna","display_name":"GPT-6 Luna","visibility":"list"}]}""";
                break;
            case "/v1/responses" when RejectReasoning && body.Contains("reasoning"):
                (status, reply) = (400, """{"error":{"code":"subscription_sharing_unsupported_capability","param":"reasoning.effort","message":"reasoning"}}""");
                break;
            case "/v1/responses" when ApiBody is not null:
                (status, type, reply) = (ApiStatus, ApiStatus == 200 ? "text/event-stream" : type, ApiBody);
                break;
            case "/v1/responses":
                using (var json = JsonDocument.Parse(body))
                {
                    var text = json.RootElement.GetProperty("input")[0].GetProperty("content").GetString()!;
                    var selected = Regex.Match(text, "<selected_text>\n(.*)\n</selected_text>", RegexOptions.Singleline).Groups[1].Value;
                    (type, reply) = ("text/event-stream", Stream("GPT ", selected));
                }
                break;
            default:
                status = 404;
                break;
        }
        context.Response.StatusCode = status;
        context.Response.ContentType = type;
        context.Response.OutputStream.Write(Encoding.UTF8.GetBytes(reply));
        context.Response.Close();
    }

    public static string Stream(params string[] parts) =>
        string.Concat(parts.Select(p => Event(new { type = "response.output_text.delta", delta = p }))) + Event(new { type = "response.completed", response = new { status = "completed" } });

    public static string Event(object data) => $"event: x\ndata: {JsonSerializer.Serialize(data)}\n\n";

    private (int, string) Token(Dictionary<string, string> sent)
    {
        if (sent["resource"] != "https://api.openai.com/v1" || sent["client_id"] != ClientId) return (400, """{"error":"invalid_client"}""");
        if (sent["grant_type"] == "refresh_token")
        {
            if (RefreshError is not null) return (400, $$"""{"error":"{{RefreshError}}"}""");
            if (sent["refresh_token"] != Refresh) return (400, """{"error":"refresh_token_reused"}""");
        }
        else if (sent["code"] != "the-code" || sent["redirect_uri"] != _asked["redirect_uri"]
            || Encode(SHA256.HashData(Encoding.ASCII.GetBytes(sent["code_verifier"]))) != _asked["code_challenge"])
        {
            return (400, """{"error":"invalid_request"}""");
        }
        var number = Interlocked.Increment(ref _tokens);
        (Access, Refresh) = ($"access-{number}", $"refresh-{number}");
        var reply = new Dictionary<string, object> { ["access_token"] = Access, ["refresh_token"] = Refresh, ["token_type"] = "Bearer", ["expires_in"] = Lifetime, ["scope"] = Scope };
        if (sent["grant_type"] != "refresh_token") reply["id_token"] = Identity();
        return (200, JsonSerializer.Serialize(reply));
    }

    private string Identity()
    {
        var head = Encode("""{"alg":"RS256","kid":"k1"}"""u8.ToArray());
        var body = Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = Address, aud = Audience ?? ClientId, sub = Subject, email = "someone@example.com", nonce = Nonce ?? _asked["nonce"],
            exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
        }));
        using var other = RSA.Create(2048);
        var signature = (WrongKey ? other : _key).SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{head}.{body}.{Encode(signature)}";
    }

    public static Dictionary<string, string> Values(string text) =>
        text.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    private static string Encode(byte[] data) => System.Buffers.Text.Base64Url.EncodeToString(data);

    public void Dispose() => _server.Close();
}
