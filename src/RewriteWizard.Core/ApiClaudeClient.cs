using System.Text;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;

namespace RewriteWizard.Core;

/// <summary>Calls the Claude API with the user's own key.</summary>
public sealed class ApiClaudeClient(string apiKey, string? baseUrl = null) : IAiClient
{
    public async Task<string> CompleteAsync(AiRequest request, IProgress<string>? progress, CancellationToken cancel)
    {
        using var client = new AnthropicClient
        {
            ApiKey = apiKey, Timeout = TimeSpan.FromMinutes(3), BaseUrl = baseUrl ?? "https://api.anthropic.com",
        };
        try
        {
            var aggregator = new BetaMessageContentAggregator();
            var soFar = new StringBuilder();
            await foreach (var item in client.Beta.Messages.CreateStreaming(Parameters(request), cancel)
                .CollectAsync(aggregator).WithCancellation(cancel))
            {
                if (item.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                {
                    soFar.Append(text.Text);
                    progress?.Report(soFar.ToString());
                }
            }
            var message = aggregator.Message();
            if (message.StopReason == "refusal") throw new AiException(Tr("Claude declined this request."));
            if (message.StopReason == "max_tokens") throw new AiException(Tr("The result was too long. Try a shorter selection."));
            var result = string.Concat(message.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(b => b.Text));
            return result.Trim().Length > 0 ? result : throw new AiException(Tr("Claude returned an empty answer. Try again."));
        }
        catch (AnthropicUnauthorizedException e) { throw new AiException(Tr("Claude did not accept the API key. Check it in Settings."), e); }
        catch (AnthropicForbiddenException e) { throw new AiException(Tr("This API key is not allowed to use the chosen model."), e); }
        catch (AnthropicNotFoundException e) { throw new AiException(Tr("The model \"{0}\" was not found. Check it in Settings.", request.Model), e); }
        catch (AnthropicRateLimitException e) { throw new AiException(Tr("You have reached a usage limit on your Claude account. Try again shortly."), e); }
        catch (AnthropicOverloadedException e) { throw new AiException(Tr("Claude is busy right now. Try again shortly."), e); }
        catch (Anthropic5xxException e) { throw new AiException(Tr("Claude had a problem. Try again shortly."), e); }
        catch (AnthropicBadRequestException e) when (e.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase))
        { throw new AiException(Tr("Your Claude Console account has no credit left. Add credit there, or switch to Claude Code in Settings."), e); }
        catch (AnthropicServiceException e) { throw new AiException(Tr("Claude could not handle the request: {0}", e.Message), e); }
        catch (AnthropicIOException e) { throw new AiException(Tr("Could not reach Claude. Check your internet connection."), e); }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested) { throw new AiException(Tr("Claude took too long to answer. Try again."), e); }
    }

    private static MessageCreateParams Parameters(AiRequest request)
    {
        var parameters = new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = 64000,
            System = request.System,
            Messages = [new BetaUserMessageParam { Content = request.User }],
            // Short edits need little thinking, and the user is waiting for them.
            OutputConfig = new BetaOutputConfig { Effort = request.Careful ? Effort.Medium : Effort.Low },
        };
        // Lets a second model answer when a safety check wrongly declines. Haiku does not offer this.
        return request.Model.Contains("haiku", StringComparison.OrdinalIgnoreCase)
            ? parameters
            : parameters with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };
    }
}
