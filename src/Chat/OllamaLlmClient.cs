using System.Net.Http.Json;
using System.Text.Json;

namespace PrimeForge;

/// <summary>A model served locally by Ollama (https://ollama.com), through its /api/chat endpoint.</summary>
public class OllamaLlmClient : ILlmClient
{
    public const string DefaultUrl = "http://localhost:11434";
    public const string DefaultModel = "llama3.2";

    // A local model on a CPU can take minutes for its first reply (loading the weights)
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public string Provider => LlmProviders.Ollama;

    public async Task<string> ReplyAsync(LlmSettings settings, string system, IReadOnlyList<LlmMessage> messages, CancellationToken cancellationToken)
    {
        var baseUrl = BaseUrl(settings.OllamaUrl);
        var model = string.IsNullOrWhiteSpace(settings.OllamaModel) ? DefaultModel : settings.OllamaModel.Trim();
        var body = new
        {
            model,
            stream = false,
            messages = new[] { new { role = "system", content = system } }
                .Concat(messages.Select(m => new { role = m.Role == "assistant" ? "assistant" : "user", content = m.Text }))
        };

        HttpResponseMessage response;
        try
        {
            response = await Http.PostAsJsonAsync(new Uri(baseUrl, "api/chat"), body, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new LlmException($"Could not reach Ollama at {baseUrl}. Is it running? Start it with `ollama serve`.", e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"Ollama took too long to answer ({model}).", e);
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = TryRead(json, "error") ?? response.ReasonPhrase;
            var hint = response.StatusCode == System.Net.HttpStatusCode.NotFound ? $" Download it with `ollama pull {model}`." : "";
            throw new LlmException($"Ollama could not answer: {error}.{hint}");
        }

        using var document = JsonDocument.Parse(json);
        var text = document.RootElement.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
            ? content.GetString()?.Trim() ?? string.Empty
            : string.Empty;
        if (text.Length == 0) throw new LlmException($"Ollama ({model}) sent back an empty reply.");
        return text;
    }

    /// <summary>The models the Ollama server has pulled (empty when it cannot be reached).</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(string? url, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await Http.GetStringAsync(new Uri(BaseUrl(url), "api/tags"), cancellationToken));
            return document.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => m.GetProperty("name").GetString() ?? string.Empty)
                .Where(n => n.Length > 0)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or LlmException)
        {
            return [];
        }
    }

    private static Uri BaseUrl(string? url)
    {
        var text = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim();
        if (!Uri.TryCreate(text.EndsWith('/') ? text : text + "/", UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new LlmException($"{text} is not an http address for Ollama.");
        return uri;
    }

    private static string? TryRead(string json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty(property, out var value) ? value.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
