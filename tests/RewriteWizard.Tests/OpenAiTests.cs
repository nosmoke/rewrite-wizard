using RewriteWizard.Core;
using RewriteWizard.Core.OpenAi;

namespace RewriteWizard.Tests;

public sealed class OpenAiTests : IDisposable
{
    private sealed class Store : IChatGptStore
    {
        public ChatGptAccount? Saved;
        public ChatGptAccount? Load() => Saved;
        public void Save(ChatGptAccount account) => Saved = account;
    }

    private static readonly HttpClient Browser = new();
    private readonly FakeOpenAi _server = new();
    private readonly Store _store = new();
    private readonly ChatGptSession _session;
    private string _page = "";

    public OpenAiTests() => _session = new(_store, OpenAiEndpoints.ForTests(_server.Address));

    public void Dispose() => _server.Dispose();

    private Task SignIn(bool another = false) => _session.SignInAsync(url => _ = Task.Run(async () => _page = await Browser.GetStringAsync(url)), another, new CancellationTokenSource(10_000).Token);

    private Task<string> Ask(IAiClient client, string model = "") => client.CompleteAsync(new(model, "rules", "<selected_text>\nשלום\n</selected_text>", true), null, default);

    private async Task Fails(Func<Task> run, string expected) => Assert.Contains(expected, (await Assert.ThrowsAsync<AiException>(run)).Message);

    private Dictionary<string, string> Asked(int index = 0) => FakeOpenAi.Values(_server.Seen.Where(s => s.StartsWith("/authorize:")).ElementAt(index)["/authorize: ?".Length..]);

    [Fact]
    public async Task Signs_in_as_a_new_app_and_answers()
    {
        await SignIn();
        Assert.True(_session.SignedIn);
        Assert.Equal("someone@example.com", _store.Saved!.Email);
        Assert.Equal(FakeOpenAi.ClientId, _store.Saved.ClientId);
        var asked = Asked();
        Assert.Equal("dynamic_agent_client", asked["client_id"]);
        Assert.Equal("Rewrite Wizard", asked["agent_name_hint"]);
        Assert.StartsWith("urn:uuid:", asked["ext_agent_host_id"]);
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/auth/callback$", asked["redirect_uri"]);
        Assert.Equal("GPT שלום", await Ask(new OpenAiClient(_session)));
    }

    [Fact]
    public async Task Sends_only_what_a_plan_allows()
    {
        await SignIn();
        await Ask(new OpenAiClient(_session));
        var body = _server.Seen.Single(s => s.StartsWith("/v1/responses:"))["/v1/responses: ".Length..];
        using var json = System.Text.Json.JsonDocument.Parse(body);
        Assert.Equal(["input", "instructions", "model", "reasoning", "store", "stream"], json.RootElement.EnumerateObject().Select(p => p.Name).Order());
        Assert.False(json.RootElement.GetProperty("store").GetBoolean());
        Assert.Equal("gpt-6-luna", json.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public async Task Tries_again_without_a_setting_that_the_model_refuses()
    {
        _server.RejectReasoning = true;
        await SignIn();
        Assert.Equal("GPT שלום", await Ask(new OpenAiClient(_session)));
        Assert.Equal(2, _server.Count("/v1/responses"));
    }

    [Fact]
    public async Task Lists_only_the_models_meant_for_people()
    {
        await SignIn();
        var models = await _session.ModelsAsync(default);
        Assert.Equal(["gpt-6.2-sol", "gpt-6-luna"], models.Select(m => m.Id));
        Assert.Equal("gpt-6.2-sol", ChatGptSession.Pick(models, quick: false));
        Assert.Equal("other", ChatGptSession.Pick([new("other", "Other")], quick: true));
    }

    [Fact]
    public async Task Refuses_an_identity_with_the_wrong_signature()
    {
        _server.WrongKey = true;
        await Fails(() => SignIn(), "could not be verified");
        Assert.False(_session.SignedIn);
    }

    [Fact]
    public async Task Refuses_an_identity_from_another_attempt()
    {
        _server.Nonce = "old";
        await Fails(() => SignIn(), "could not be verified");
    }

    [Fact]
    public async Task Refuses_an_identity_meant_for_another_app()
    {
        _server.Audience = "oaiapp_other";
        await Fails(() => SignIn(), "could not be verified");
    }

    [Fact]
    public async Task Stops_when_the_user_says_no()
    {
        _server.SignInError = "access_denied";
        await Fails(() => SignIn(), "access was not allowed");
        Assert.Equal(0, _server.Count("/token"));
    }

    [Fact]
    public async Task Ignores_a_callback_from_someone_else()
    {
        var cancel = new CancellationTokenSource(10_000);
        await _session.SignInAsync(url => _ = Task.Run(async () =>
        {
            var callback = FakeOpenAi.Values(new Uri(url).Query.TrimStart('?'))["redirect_uri"];
            Assert.Equal(404, (int)(await Browser.GetAsync(callback + "?state=wrong&code=stolen&client_id=evil")).StatusCode);
            using var strange = new HttpRequestMessage(HttpMethod.Get, callback + "?code=x") { Headers = { Host = "evil.example" } };
            Assert.Equal(404, (int)(await Browser.SendAsync(strange)).StatusCode);
            await Browser.GetAsync(url);
        }), false, cancel.Token);
        Assert.True(_session.SignedIn);
    }

    [Fact]
    public async Task Says_when_the_plan_may_not_be_used()
    {
        _server.Scope = "openid profile email";
        await Fails(() => SignIn(), "did not allow the use of your plan");
        Assert.False(_session.SignedIn);
        Assert.Null(_store.Saved!.AccessToken);
        // The next try must ask for the permission again.
        _server.Scope += " chatgpt.tokens.use.direct";
        await SignIn();
        Assert.Equal("consent", Asked(1)["prompt"]);
        Assert.True(_session.SignedIn);
        Assert.False(_store.Saved!.PlanRefused);
    }

    [Fact]
    public async Task Refuses_an_answer_from_another_sign_in_service()
    {
        _server.CallbackIssuer = "https://evil.example";
        await Fails(() => SignIn(), "incomplete");
        Assert.Equal(0, _server.Count("/token"));
    }

    [Fact]
    public async Task Renews_once_for_several_requests_and_keeps_the_new_token()
    {
        _server.Lifetime = 1;
        await SignIn();
        _server.Lifetime = 3600;
        var tokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _session.GetTokenAsync(null, default)));
        Assert.All(tokens, t => Assert.Equal("access-2", t));
        Assert.Equal(2, _server.Count("/token"));
        Assert.Equal("refresh-2", _store.Saved!.RefreshToken);
    }

    [Fact]
    public async Task Renews_a_token_that_ended_early()
    {
        await SignIn();
        await _session.ModelsAsync(default);
        _store.Saved = _store.Saved! with { AccessToken = "stale" };
        var restarted = new ChatGptSession(_store, OpenAiEndpoints.ForTests(_server.Address));
        Assert.Equal("GPT שלום", await Ask(new OpenAiClient(restarted), "gpt-6.2-sol"));
        Assert.Equal(2, _server.Count("/v1/responses"));
    }

    [Theory]
    [InlineData("invalid_grant", false)]
    [InlineData("refresh_token_reused", false)]
    [InlineData("server_error", true)]
    public async Task Signs_out_only_when_the_sign_in_is_really_over(string error, bool staysSignedIn)
    {
        _server.Lifetime = 1;
        await SignIn();
        _server.RefreshError = error;
        await Assert.ThrowsAsync<AiException>(() => Ask(new OpenAiClient(_session), "gpt-6.2-sol"));
        Assert.Equal(staysSignedIn, _session.SignedIn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signs_out_here_and_at_OpenAI_and_remembers_the_registration(bool fails)
    {
        _server.RevokeFails = fails;
        await SignIn();
        var host = _store.Saved!.HostId;
        Assert.Equal(!fails, await _session.SignOutAsync());
        Assert.False(_session.SignedIn);
        Assert.Null(_store.Saved!.AccessToken);
        Assert.Contains("token=refresh-1&token_type_hint=refresh_token", _server.Seen.Single(s => s.StartsWith("/revoke:")));
        await SignIn();
        var again = Asked(1);
        Assert.Equal(FakeOpenAi.ClientId, again["client_id"]);
        Assert.Equal(host, again["ext_agent_host_id"]);
        Assert.False(again.ContainsKey("agent_name_hint"));
    }

    [Fact]
    public async Task Another_account_must_be_chosen_on_purpose()
    {
        await SignIn();
        await _session.SignOutAsync();
        _server.Subject = "user-2";
        await Fails(() => SignIn(), "different ChatGPT account");
        await SignIn(another: true);
        Assert.Equal("user-2", _store.Saved!.Subject);
        Assert.Equal("dynamic_agent_client", Asked(2)["client_id"]);
    }

    [Theory]
    [InlineData(200, "data: {\"type\":\"response.output_text.delta\",\"delta\":\"half\"}\n\n", "ended too early")]
    [InlineData(200, "data: {\"type\":\"response.incomplete\",\"response\":{\"incomplete_details\":{\"reason\":\"max_output_tokens\"}}}\n\n", "too long")]
    [InlineData(200, "data: {\"type\":\"response.incomplete\",\"response\":{\"incomplete_details\":{\"reason\":\"content_filter\"}}}\n\n", "declined")]
    [InlineData(200, "data: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"subscription_sharing_usage_limit_exceeded\"}}}\n\n", "Usage limit reached")]
    [InlineData(200, "data: {\"type\":\"error\",\"code\":\"server\",\"message\":\"Broken\"}\n\n", "Broken")]
    [InlineData(200, "data: {\"type\":\"response.completed\"}\n\n", "empty answer")]
    [InlineData(200, "data: nope\n\n", "could not be read")]
    [InlineData(403, "{\"error\":{\"code\":\"subscription_sharing_user_not_eligible\"}}", "can't be used in other apps")]
    [InlineData(403, "{\"detail\":\"region\"}", "country")]
    [InlineData(503, "<html>", "had a problem")]
    public async Task Explains_failures_and_never_returns_half_an_answer(int status, string reply, string expected)
    {
        await SignIn();
        (_server.ApiStatus, _server.ApiBody) = (status, reply);
        await Fails(() => Ask(new OpenAiClient(_session)), expected);
    }

    [Fact]
    public async Task Links_to_the_usage_page_when_a_limit_is_reached()
    {
        await SignIn();
        (_server.ApiStatus, _server.ApiBody) = (429, """{"error":{"code":"subscription_sharing_usage_limit_exceeded"}}""");
        var error = await Assert.ThrowsAsync<AiException>(() => Ask(new OpenAiClient(_session)));
        Assert.Equal("https://chatgpt.com/settings/usage", error.Link);
    }

    [Fact]
    public async Task Works_with_an_API_key()
    {
        var endpoints = OpenAiEndpoints.ForTests(_server.Address);
        Assert.Equal("GPT שלום", await Ask(new OpenAiClient("sk-test", endpoints), "gpt-6-luna"));
        await Fails(() => Ask(new OpenAiClient("sk-wrong", endpoints), "gpt-6-luna"), "did not accept the API key");
    }

    [Fact]
    public async Task Cancelling_the_sign_in_ends_it()
    {
        var cancel = new CancellationTokenSource(200);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _session.SignInAsync(_ => { }, false, cancel.Token));
        Assert.False(_session.SignedIn);
    }

    [Fact]
    public void Test_servers_must_be_on_this_computer() => Assert.Throws<ArgumentException>(() => OpenAiEndpoints.ForTests("http://example.com"));

    [Fact]
    public async Task Never_shows_tokens_in_an_error_file()
    {
        await SignIn();
        Assert.DoesNotContain("access-", _store.Saved!.ToString());
        Assert.DoesNotContain("refresh-", _store.Saved!.ToString());
    }

    [Fact]
    public void Each_connection_keeps_its_own_models()
    {
        var settings = new AppSettings();
        settings.ChooseModels(ConnectionKind.ChatGptPlan, "a", "b");
        settings.Connection = ConnectionKind.OpenAiKey;
        Assert.Equal(AppSettings.DefaultOpenAiStrongModel, settings.ModelFor(new WritingAction { Model = ModelChoice.Strong }));
        settings.Connection = ConnectionKind.ChatGptPlan;
        Assert.Equal("a", settings.ModelFor(new WritingAction { Model = ModelChoice.Quick }));
        Assert.Equal("ChatGPT", settings.AssistantName);
        settings.Connection = ConnectionKind.ClaudeCode;
        Assert.Equal(AppSettings.DefaultQuickModel, settings.ModelFor(new WritingAction { Model = ModelChoice.Quick }));
        Assert.Equal("Claude", settings.AssistantName);
    }
}
