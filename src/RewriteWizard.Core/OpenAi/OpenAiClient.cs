using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace RewriteWizard.Core.OpenAi;

/// <summary>Calls the OpenAI Responses API, with an API key or with the user's ChatGPT plan.</summary>
public sealed class OpenAiClient : IAiClient
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string? _key;
    private readonly ChatGptSession? _session;
    private readonly string _api;

    public OpenAiClient(string apiKey, OpenAiEndpoints? endpoints = null) => (_key, _api) = (apiKey, (endpoints ?? OpenAiEndpoints.Live).Api);

    public OpenAiClient(ChatGptSession session) => (_session, _api) = (session, session.Endpoints.Api);

    public async Task<string> CompleteAsync(AiRequest request, IProgress<string>? progress, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            var model = request.Model;
            if (model.Length == 0 && _session is not null) model = ChatGptSession.Pick(await _session.ModelsAsync(limit.Token), request.Quick);
            var token = _key ?? await _session!.GetTokenAsync(null, limit.Token);
            var response = await SendAsync(request, model, token, thinkLess: true, limit.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized && _session is not null)
            {
                // The token can end early. One renewal settles whether the sign-in itself still works.
                response.Dispose();
                token = await _session.GetTokenAsync(token, limit.Token);
                response = await SendAsync(request, model, token, thinkLess: true, limit.Token);
            }
            if (response.StatusCode == HttpStatusCode.BadRequest && (await response.Content.ReadAsStringAsync(limit.Token)).Contains("reasoning"))
            {
                // Not every model takes this setting, and the user can pick any that the plan offers.
                response.Dispose();
                response = await SendAsync(request, model, token, thinkLess: false, limit.Token);
            }
            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    throw OpenAiErrors.FromHttp((int)response.StatusCode, await response.Content.ReadAsStringAsync(limit.Token), _session is not null);
                return await ReadAsync(response, progress, limit.Token);
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new AiException(Tr("Could not reach OpenAI. Check your internet connection."), e); }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw new AiException(Tr("ChatGPT took too long to answer. Try again."), e); }
    }

    private async Task<HttpResponseMessage> SendAsync(AiRequest request, string model, string token, bool thinkLess, CancellationToken cancel)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, _api + "/responses");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["instructions"] = request.System,
            ["input"] = new[] { new { role = "user", content = request.User } },
            // OpenAI keeps no copy for later requests. Both settings are required with a ChatGPT plan.
            ["store"] = false,
            ["stream"] = true,
        };
        // Short edits need little thinking, and the user is waiting for them.
        if (thinkLess) body["reasoning"] = new { effort = request.Careful ? "medium" : "low" };
        message.Content = JsonContent.Create(body);
        return await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancel);
    }

    private async Task<string> ReadAsync(HttpResponseMessage response, IProgress<string>? progress, CancellationToken cancel)
    {
        var plan = _session is not null;
        var text = new StringBuilder();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel), Encoding.UTF8);
        while (await reader.ReadLineAsync(cancel) is { } line)
        {
            if (!line.StartsWith("data:")) continue;
            var data = line[5..].Trim();
            if (data is "" or "[DONE]") continue;
            using var json = Parse(data);
            var item = json.RootElement;
            switch (Text(item, "type"))
            {
                case "response.output_text.delta":
                    text.Append(Text(item, "delta"));
                    progress?.Report(text.ToString());
                    break;
                case "response.refusal.delta" or "response.refusal.done":
                    throw new AiException(Tr("ChatGPT declined this request."));
                case "response.completed":
                    return text.ToString().Trim().Length > 0 ? text.ToString() : throw new AiException(Tr("ChatGPT returned an empty answer. Try again."));
                case "response.incomplete":
                    var reason = item.TryGetProperty("response", out var r) && r.TryGetProperty("incomplete_details", out var d) ? Text(d, "reason") : null;
                    throw new AiException(reason == "content_filter" ? Tr("ChatGPT declined this request.") : Tr("The result was too long. Try a shorter selection."));
                case "response.failed":
                    var error = item.TryGetProperty("response", out var failed) && failed.TryGetProperty("error", out var e) ? e : default;
                    throw OpenAiErrors.FromCode(Text(error, "code"), Text(error, "message"), 0, plan);
                case "error":
                    var detail = item.TryGetProperty("error", out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : item;
                    throw OpenAiErrors.FromCode(Text(detail, "code"), Text(detail, "message"), 0, plan);
            }
        }
        // Half an answer must never replace the user's text.
        throw new AiException(Tr("The connection to ChatGPT ended too early. Try again."));
    }

    private static JsonDocument Parse(string data)
    {
        try { return JsonDocument.Parse(data); }
        catch (JsonException e) { throw new AiException(Tr("ChatGPT's answer could not be read. Try again."), e); }
    }

    private static string? Text(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
