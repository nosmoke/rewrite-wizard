using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RewriteWizard.Core.OpenAi;

public sealed record ChatGptModel(string Id, string Name);

/// <summary>
/// Signs in with ChatGPT and keeps the sign-in fresh, following OpenAI's documentation for open-source apps:
/// https://developers.openai.com/siwc/token-sharing-open-source
/// </summary>
public sealed class ChatGptSession(IChatGptStore store, OpenAiEndpoints? endpoints = null)
{
    private const string NewClient = "dynamic_agent_client", PlanScope = "chatgpt.tokens.use.direct", Resource = "https://api.openai.com/v1";
    private const string Scopes = "openid profile email offline_access resource.invoke " + PlanScope;
    private static string Expired => Tr("Your ChatGPT sign-in has ended. Open Settings and choose Continue with ChatGPT.");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private IReadOnlyList<ChatGptModel>? _models;

    public OpenAiEndpoints Endpoints { get; } = endpoints ?? OpenAiEndpoints.Live;
    public ChatGptAccount? Account { get; private set; } = store.Load();
    public bool SignedIn => Account?.SignedIn == true;

    /// <param name="openBrowser">Opens the sign-in page.</param>
    /// <param name="another">Connects a different account in place of the one used before.</param>
    public async Task SignInAsync(Action<string> openBrowser, bool another, CancellationToken cancel)
    {
        var known = another || Account?.ClientId is null ? null : Account;
        // Saved before the first sign-in, so that a second attempt is not a second installation.
        var draft = known ?? new ChatGptAccount { HostId = Account?.HostId ?? new ChatGptAccount().HostId };
        if (Account is null) Keep(draft);

        using var listener = new SignInListener();
        string state = Secret(), nonce = Secret(), verifier = Secret();
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = known?.ClientId ?? NewClient,
            ["agent_name_hint"] = known is null ? "Rewrite Wizard" : null,
            ["ext_agent_host_id"] = draft.HostId,
            ["login_hint"] = known?.Email,
            ["response_type"] = "code",
            ["redirect_uri"] = listener.Address,
            ["scope"] = Scopes,
            ["resource"] = Resource,
            ["state"] = state,
            ["nonce"] = nonce,
            // Without this, OpenAI signs a known account in again without asking for the permission that is missing.
            ["prompt"] = known?.PlanRefused == true ? "consent" : null,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
        };
        openBrowser(Endpoints.Authorize + "?" + string.Join("&", query.Where(p => p.Value is not null).Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value!)}")));

        var back = await listener.WaitAsync(state, cancel);
        if (back.TryGetValue("error", out var error))
        {
            throw new AiException(error == "access_denied"
                ? Tr("ChatGPT was not connected, because access was not allowed in the browser.")
                : Tr("ChatGPT refused the sign-in ({0}).", error));
        }
        var clientId = back.GetValueOrDefault("client_id") ?? known?.ClientId;
        var foreign = back.TryGetValue("iss", out var issuer) && issuer != Endpoints.Issuer;
        if (foreign || clientId is null or NewClient || !back.TryGetValue("code", out var code) || (known is not null && clientId != known.ClientId))
            throw new AiException(Tr("The answer from ChatGPT was incomplete. Try again."));

        await _oneAtATime.WaitAsync(cancel);
        try { await ExchangeAsync(draft with { ClientId = clientId }, code, verifier, nonce, listener.Address, cancel); }
        finally { _oneAtATime.Release(); }
    }

    private async Task ExchangeAsync(ChatGptAccount draft, string code, string verifier, string nonce, string address, CancellationToken cancel)
    {
        var clientId = draft.ClientId!;
        var (status, reply) = await PostAsync(Endpoints.Token, new()
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId, ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = address, ["resource"] = Resource,
        }, cancel);
        using (reply)
        {
            if (status != HttpStatusCode.OK || Text(reply, "id_token") is not { } idToken || Text(reply, "access_token") is not { } access)
                throw new AiException(Tr("ChatGPT did not complete the sign-in. Try again."));
            var keys = await GetAsync(await DiscoverAsync("jwks_uri", cancel), cancel);
            var (subject, email) = IdToken.Check(idToken, keys, Endpoints.Issuer, clientId, nonce, DateTimeOffset.UtcNow);
            if (draft.Subject is not null && draft.Subject != subject)
                throw new AiException(Tr("You signed in with a different ChatGPT account. Choose \"Use another account\" to switch."));
            // Remembered even without permission to use the plan, so that the next try can ask again.
            var account = draft with { Subject = subject, Email = email };
            if (!(Text(reply, "scope") ?? "").Split(' ').Contains(PlanScope) || Text(reply, "refresh_token") is not { } refresh)
            {
                Keep(account.WithoutTokens() with { PlanRefused = true });
                throw new AiException(Tr("You are signed in, but ChatGPT did not allow the use of your plan. Your plan or workspace may not support it. You can use an OpenAI API key instead."));
            }
            Keep(account with { AccessToken = access, RefreshToken = refresh, ExpiresAt = Expiry(reply), PlanRefused = false });
            _models = null;
        }
    }

    /// <summary>Returns a valid access token, and renews it first when it is about to end.</summary>
    /// <param name="rejected">A token that was just refused, and must not be used again.</param>
    public async Task<string> GetTokenAsync(string? rejected, CancellationToken cancel)
    {
        // One at a time: every renewal replaces the refresh token, and using an old one ends the sign-in.
        await _oneAtATime.WaitAsync(cancel);
        try
        {
            if (Account is not { RefreshToken: { } refresh, ClientId: { } clientId } account) throw new AiException(Tr("Connect ChatGPT in Settings first."));
            if (account.AccessToken is { } current && current != rejected && account.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return current;
            // Not cancelled halfway, which could lose the new refresh token.
            var (status, reply) = await PostAsync(Endpoints.Token, new()
            {
                ["grant_type"] = "refresh_token", ["client_id"] = clientId, ["refresh_token"] = refresh, ["resource"] = Resource,
            }, CancellationToken.None);
            using (reply)
            {
                if (status == HttpStatusCode.OK && Text(reply, "access_token") is { } access)
                {
                    Keep(account with { AccessToken = access, RefreshToken = Text(reply, "refresh_token") ?? refresh, ExpiresAt = Expiry(reply) });
                    return access;
                }
                if ((Text(reply, "error") ?? ErrorCode(reply)) is "invalid_grant" or "invalid_refresh_token" or "token_expired"
                    or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused")
                {
                    Keep(account.WithoutTokens());
                    throw new AiException(Expired);
                }
                throw new AiException(Tr("ChatGPT could not renew your sign-in right now. Try again shortly."));
            }
        }
        finally { _oneAtATime.Release(); }
    }

    /// <summary>Signs out here and at OpenAI. Returns false when OpenAI could not be told.</summary>
    public async Task<bool> SignOutAsync()
    {
        await _oneAtATime.WaitAsync();
        try
        {
            if (Account is not { RefreshToken: { } refresh, ClientId: { } clientId } account) return true;
            var confirmed = false;
            try
            {
                var address = await DiscoverAsync("revocation_endpoint", default);
                var (status, reply) = await PostAsync(address, new() { ["token"] = refresh, ["token_type_hint"] = "refresh_token", ["client_id"] = clientId }, default);
                reply?.Dispose();
                confirmed = status == HttpStatusCode.OK;
            }
            catch (AiException) { }
            Keep(account.WithoutTokens());
            _models = null;
            return confirmed;
        }
        finally { _oneAtATime.Release(); }
    }

    /// <summary>The models that this account can use, in OpenAI's order.</summary>
    public async Task<IReadOnlyList<ChatGptModel>> ModelsAsync(CancellationToken cancel)
    {
        if (_models is not null) return _models;
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoints.Api + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(null, cancel));
        using var response = await SendAsync(request, cancel);
        var body = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode) throw OpenAiErrors.FromHttp((int)response.StatusCode, body, plan: true);
        try
        {
            using var json = JsonDocument.Parse(body);
            var models = json.RootElement.GetProperty("models").EnumerateArray()
                .Where(m => Text(m, "visibility") == "list" && Text(m, "slug") is not null)
                .Select(m => new ChatGptModel(Text(m, "slug")!, Text(m, "display_name") ?? Text(m, "slug")!)).ToList();
            return models.Count > 0 ? _models = models : throw new AiException(Tr("ChatGPT offers no models for this account."));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new AiException(Tr("ChatGPT's list of models could not be read."), e);
        }
    }

    /// <summary>The model for "Automatic": a small one for quick fixes, and the everyday one for rewriting.</summary>
    public static string Pick(IReadOnlyList<ChatGptModel> models, bool quick)
    {
        var wanted = quick ? new[] { "luna", "mini", "terra" } : ["sol"];
        return (wanted.Select(w => models.FirstOrDefault(m => m.Id.Contains(w, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(m => m is not null) ?? models[0]).Id;
    }

    private void Keep(ChatGptAccount account)
    {
        // First in memory: a renewed sign-in keeps working even if the disk is full.
        Account = account;
        store.Save(account);
    }

    private async Task<string> DiscoverAsync(string name, CancellationToken cancel)
    {
        try
        {
            using var json = JsonDocument.Parse(await GetAsync(Endpoints.Discovery, cancel));
            if (Text(json, name) is { } address && Endpoints.Trusts(address)) return address;
        }
        catch (JsonException) { }
        throw new AiException(Tr("ChatGPT's sign-in service gave an unexpected answer. Try again later."));
    }

    private static async Task<string> GetAsync(string address, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        using var response = await SendAsync(request, cancel);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cancel)
            : throw new AiException(Tr("ChatGPT's sign-in service is not available right now. Try again shortly."));
    }

    private static async Task<(HttpStatusCode Status, JsonDocument? Reply)> PostAsync(string address, Dictionary<string, string> fields, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(fields) };
        using var response = await SendAsync(request, cancel);
        try { return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel))); }
        catch (JsonException) { return (response.StatusCode, null); }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        try { return await Http.SendAsync(request, cancel); }
        catch (HttpRequestException e) { throw new AiException(Tr("Could not reach ChatGPT. Check your internet connection."), e); }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw new AiException(Tr("ChatGPT took too long to answer. Try again."), e); }
    }

    private static DateTimeOffset Expiry(JsonDocument? reply) => DateTimeOffset.UtcNow.AddSeconds(
        reply!.RootElement.TryGetProperty("expires_in", out var seconds) && seconds.TryGetInt32(out var n) ? n : 3600);

    private static string? Text(JsonDocument? json, string name) => json is null ? null : Text(json.RootElement, name);

    private static string? Text(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? ErrorCode(JsonDocument? json) =>
        json?.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("error", out var error) ? Text(error, "code") : null;

    private static string Secret() => Encode(RandomNumberGenerator.GetBytes(32));
    private static string Encode(byte[] data) => System.Buffers.Text.Base64Url.EncodeToString(data);
}
