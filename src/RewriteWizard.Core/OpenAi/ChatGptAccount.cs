namespace RewriteWizard.Core.OpenAi;

/// <summary>One ChatGPT sign-in. After signing out, the tokens are gone and the rest stays for the next sign-in.</summary>
public sealed record ChatGptAccount
{
    /// <summary>A random name for this installation, which OpenAI asks for. It says nothing about the user.</summary>
    public string HostId { get; init; } = "urn:uuid:" + Guid.NewGuid();
    /// <summary>The registration that OpenAI issued for this account.</summary>
    public string? ClientId { get; init; }
    public string? Subject { get; init; }
    public string? Email { get; init; }
    public string? AccessToken { get; init; }
    public string? RefreshToken { get; init; }
    /// <summary>Signed in without permission to use the plan, so the next sign-in has to ask for it again.</summary>
    public bool PlanRefused { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }

    public bool SignedIn => RefreshToken is not null;

    public ChatGptAccount WithoutTokens() => this with { AccessToken = null, RefreshToken = null, ExpiresAt = default };

    // The tokens must not end up in an error file.
    public override string ToString() => SignedIn ? "ChatGPT account, signed in" : "ChatGPT account, signed out";
}

public interface IChatGptStore
{
    ChatGptAccount? Load();
    /// <summary>Throws an <see cref="AiException"/> when it can't be saved.</summary>
    void Save(ChatGptAccount account);
}
