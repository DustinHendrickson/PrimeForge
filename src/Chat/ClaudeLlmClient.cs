using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace PrimeForge;

/// <summary>Claude through the official Anthropic SDK (the Messages API).</summary>
public class ClaudeLlmClient : ILlmClient
{
    public const string DefaultModel = "claude-opus-5-5";

    /// <summary>The models the settings panel offers.</summary>
    public static readonly IReadOnlyList<string> Models = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "claude-fable-5-2"];

    /// <summary>Models that take server-side refusal fallbacks ("default": the API picks the fallback for the refusal's category).</summary>
    private static readonly HashSet<string> FallbackModels = new(StringComparer.Ordinal)
    {
        "claude-fable-5-2", "claude-fable-5-1", "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5"
    };

    private readonly object _lock = new();
    private AnthropicClient? _client;
    private string? _clientKey;

    public string Provider => LlmProviders.Claude;

    public async Task<string> ReplyAsync(LlmSettings settings, string system, IReadOnlyList<LlmMessage> messages, CancellationToken cancellationToken)
    {
        var model = string.IsNullOrWhiteSpace(settings.ClaudeModel) ? DefaultModel : settings.ClaudeModel;
        var fallbacks = FallbackModels.Contains(model);
        var history = messages
            .Select(m => m.Role == "assistant"
                ? (BetaMessageParam)new BetaAssistantMessageParam { Content = m.Text }
                : new BetaUserMessageParam { Content = m.Text })
            .ToList();

        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = 16000,
            System = system,
            // A chat turn: short conversational replies, where low effort keeps the demo responsive
            OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
            Messages = history,
        };
        if (fallbacks)
        {
            // A declined request is re-served by the recommended fallback model inside the same call
            parameters = parameters with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };
        }

        BetaMessage response;
        try
        {
            response = await Client(settings.ClaudeApiKey).Beta.Messages.Create(parameters, cancellationToken);
        }
        catch (AnthropicUnauthorizedException e) when (string.IsNullOrWhiteSpace(settings.ClaudeApiKey)
                                                         && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
        {
            throw new LlmException("Claude needs an API key. Paste one in Settings, or start PrimeForge with ANTHROPIC_API_KEY set.", e);
        }
        catch (AnthropicUnauthorizedException e)
        {
            throw new LlmException("Claude rejected the API key. Check it in Settings.", e);
        }
        catch (AnthropicForbiddenException e)
        {
            throw new LlmException($"This API key may not use {model}.", e);
        }
        catch (AnthropicNotFoundException e)
        {
            throw new LlmException($"Claude has no model called {model}.", e);
        }
        catch (AnthropicRateLimitException e)
        {
            throw new LlmException("Claude is rate limiting this API key. Wait a moment, then send again.", e);
        }
        catch (AnthropicOverloadedException e)
        {
            throw new LlmException("Claude is overloaded right now. Send again in a moment.", e);
        }
        catch (AnthropicServiceException e)
        {
            throw new LlmException($"Claude returned an error: {e.Message}", e);
        }
        catch (AnthropicIOException e)
        {
            throw new LlmException($"Could not reach the Anthropic API: {e.Message}", e);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Typically no credentials at all
            throw new LlmException(
                $"Could not call Claude ({e.Message}). Paste an API key in Settings, set ANTHROPIC_API_KEY, or run `ant auth login`.", e);
        }

        if (response.StopReason == "refusal") throw new LlmException("Claude declined to answer that message.");
        var text = string.Join("\n\n", response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text)).Trim();
        if (text.Length == 0) throw new LlmException("Claude sent back an empty reply.");
        return text;
    }

    /// <summary>One client per key: a pasted key, or none (the SDK finds ANTHROPIC_API_KEY or an `ant auth login` profile).</summary>
    private AnthropicClient Client(string? apiKey)
    {
        var key = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        lock (_lock)
        {
            if (_client == null || _clientKey != key)
            {
                _client = key == null ? new AnthropicClient() : new AnthropicClient { ApiKey = key };
                _clientKey = key;
            }
            return _client;
        }
    }
}
