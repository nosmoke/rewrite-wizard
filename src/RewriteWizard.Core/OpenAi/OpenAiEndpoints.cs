namespace RewriteWizard.Core.OpenAi;

/// <summary>The addresses from OpenAI's "Sign in with ChatGPT" and Responses API documentation.</summary>
public sealed record OpenAiEndpoints(string Issuer, string Authorize, string Token, string Discovery, string Api)
{
    public const string UsagePage = "https://chatgpt.com/settings/usage";

    public static OpenAiEndpoints Live { get; } = new(
        "https://auth.openai.com",
        "https://auth.openai.com/api/accounts/authorize",
        "https://auth.openai.com/api/accounts/oauth/token",
        "https://auth.openai.com/.well-known/openid-configuration",
        "https://api.openai.com/v1");

    /// <summary>A stand-in server for tests. Only this computer is accepted, so that no setting can send a sign-in elsewhere.</summary>
    public static OpenAiEndpoints ForTests(string address)
    {
        var uri = new Uri(address);
        if (uri.Host != "127.0.0.1") throw new ArgumentException("The test server must be on this computer.");
        var root = uri.GetLeftPart(UriPartial.Authority);
        return new(root, root + "/authorize", root + "/token", root + "/.well-known/openid-configuration", root + "/v1");
    }

    /// <summary>Addresses that the sign-in server names itself must belong to the same server.</summary>
    public bool Trusts(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.GetLeftPart(UriPartial.Authority) == Issuer;
}
