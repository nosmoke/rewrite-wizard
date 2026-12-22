using System.Text.Json;

namespace RewriteWizard.Core.OpenAi;

/// <summary>Puts OpenAI's error codes into plain words.</summary>
internal static class OpenAiErrors
{
    public static AiException FromHttp(int status, string body, bool plan)
    {
        string? code = null, message = null;
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                (code, message) = (Text(error, "code"), Text(error, "message"));
        }
        catch (JsonException) { }
        return FromCode(code, message, status, plan);
    }

    public static AiException FromCode(string? code, string? message, int status, bool plan) => new((code, status) switch
    {
        ("subscription_sharing_usage_limit_exceeded", _) => Tr("Usage limit reached. Review your plan or this app's limit in ChatGPT settings."),
        ("subscription_sharing_user_not_eligible", _) => Tr("This ChatGPT account or workspace can't be used in other apps. Use an OpenAI API key or Claude instead."),
        ("subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable", _) => Tr("ChatGPT could not check your plan right now. Try again shortly."),
        ("subscription_sharing_invalid_user", _) => Tr("ChatGPT no longer accepts this sign-in. Sign in again in Settings."),
        ("insufficient_quota", _) => Tr("Your OpenAI account has no credit left. Add credit there, or choose another connection in Settings."),
        ("context_length_exceeded", _) => Tr("The selection is too long for this model. Try a shorter one."),
        ("model_not_found", _) or (_, 404) => Tr("The chosen model is not available to you. Choose another one in Settings."),
        (_, 401) => plan ? Tr("ChatGPT no longer accepts this sign-in. Sign in again in Settings.") : Tr("OpenAI did not accept the API key. Check it in Settings."),
        (_, 403) => plan ? Tr("ChatGPT did not allow this. Your plan, workspace or country may not support use in other apps.") : Tr("This API key is not allowed to use the chosen model."),
        (_, 429) => Tr("You have reached a usage limit at OpenAI. Try again shortly."),
        (_, >= 500) => Tr("OpenAI had a problem. Try again shortly."),
        _ => string.IsNullOrWhiteSpace(message) ? Tr("OpenAI could not handle the request.") : Tr("OpenAI could not handle the request: {0}", message[..Math.Min(message.Length, 300)]),
    })
    {
        Link = code == "subscription_sharing_usage_limit_exceeded" ? OpenAiEndpoints.UsagePage : null,
    };

    private static string? Text(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
