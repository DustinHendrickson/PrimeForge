namespace PrimeForge;

/// <summary>Which model, if any, the demo chat talks to.</summary>
public static class LlmProviders
{
    /// <summary>PrimeForge alone: it remembers, checks and answers from memory, and writes no prose.</summary>
    public const string None = "none";

    /// <summary>Claude, through the Anthropic API.</summary>
    public const string Claude = "claude";

    /// <summary>A model served locally by Ollama.</summary>
    public const string Ollama = "ollama";

    public static readonly IReadOnlyList<string> All = [None, Claude, Ollama];
}

public class LlmMessage
{
    /// <summary>user or assistant.</summary>
    public string Role { get; set; } = "user";

    public string Text { get; set; } = string.Empty;
}

/// <summary>The chat's model settings. Held in memory only: nothing here is written to disk.</summary>
public class LlmSettings
{
    public string Provider { get; set; } = LlmProviders.None;
    public string ClaudeModel { get; set; } = ClaudeLlmClient.DefaultModel;

    /// <summary>Pasted in the settings panel. Null: the SDK's own lookup (ANTHROPIC_API_KEY, then an `ant auth login` profile).</summary>
    public string? ClaudeApiKey { get; set; }

    public string OllamaUrl { get; set; } = OllamaLlmClient.DefaultUrl;
    public string OllamaModel { get; set; } = OllamaLlmClient.DefaultModel;

    public LlmSettings Copy() => (LlmSettings)MemberwiseClone();
}

/// <summary>Writes the model's side of the conversation.</summary>
public interface ILlmClient
{
    /// <summary>See LlmProviders.</summary>
    string Provider { get; }

    /// <summary>The model's reply to the conversation so far (messages alternate user / assistant and end with the user).</summary>
    /// <exception cref="LlmException">The model could not be reached or would not answer; the message is for the user.</exception>
    Task<string> ReplyAsync(LlmSettings settings, string system, IReadOnlyList<LlmMessage> messages, CancellationToken cancellationToken);
}

/// <summary>A model call that failed, with a message written for the person using the demo.</summary>
public class LlmException : Exception
{
    public LlmException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
