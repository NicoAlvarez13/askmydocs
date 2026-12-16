using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Common;

namespace AskMyDocs.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>
    /// Base URL of any OpenAI-compatible server. Ollama on this computer: http://localhost:11434/v1.
    /// Swap it (and the key and model names) to use a cloud provider instead.
    /// </summary>
    public string BaseUrl { get; set; } = "http://localhost:11434/v1";

    /// <summary>Ollama ignores the key; cloud providers require it.</summary>
    public string ApiKey { get; set; } = "ollama";

    public string ChatModel { get; set; } = "gemma4:e4b";
    public string EmbeddingModel { get; set; } = "bge-m3";

    /// <summary>Low values keep answers close to the documents.</summary>
    public double Temperature { get; set; } = 0.1;

    public int MaxTokens { get; set; } = 800;

    /// <summary>
    /// "none" turns off the step-by-step reasoning of thinking models, which is faster and enough for this task.
    /// Leave empty for providers that do not accept the parameter.
    /// </summary>
    public string? ReasoningEffort { get; set; } = "none";

    public int TimeoutSeconds { get; set; } = 300;
}

public sealed record AiStatus(
    string BaseUrl,
    string ChatModel,
    string EmbeddingModel,
    bool Reachable,
    IReadOnlyList<string> MissingModels,
    string Message);

/// <summary>
/// Talks to any server that implements the OpenAI chat-completions and embeddings endpoints:
/// Ollama locally, or OpenAI, Azure OpenAI, Groq and others in the cloud.
/// Plain HttpClient and System.Text.Json, so there is no provider SDK to keep in sync.
/// </summary>
public sealed class OpenAiCompatibleClient : IChatClient, IEmbeddingClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly AiOptions _options;

    public OpenAiCompatibleClient(HttpClient http, AiOptions options)
    {
        _http = http;
        _options = options;
        _http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
    }

    string IChatClient.ModelName => _options.ChatModel;
    string IEmbeddingClient.ModelName => _options.EmbeddingModel;

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken cancellationToken)
    {
        if (inputs.Count == 0) return [];

        var response = await SendAsync<EmbeddingsResponse>(
            "embeddings", new EmbeddingsRequest(_options.EmbeddingModel, inputs), _options.EmbeddingModel, cancellationToken);

        var data = response.Data ?? [];
        return data.OrderBy(d => d.Index).Select(d => d.Embedding ?? []).ToList();
    }

    public async Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var request = new ChatRequest(
            Model: _options.ChatModel,
            Messages: messages.Select(m => new ChatRequestMessage(m.Role, m.Content)).ToList(),
            Temperature: _options.Temperature,
            MaxTokens: _options.MaxTokens,
            ReasoningEffort: string.IsNullOrWhiteSpace(_options.ReasoningEffort) ? null : _options.ReasoningEffort,
            Stream: false);

        var response = await SendAsync<ChatResponse>("chat/completions", request, _options.ChatModel, cancellationToken);
        return response.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty;
    }

    /// <summary>Checks that the server answers and that both models are installed.</summary>
    public async Task<AiStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync("models", cancellationToken);
            if (!response.IsSuccessStatusCode)
                return Status(false, [], $"El servidor de IA respondió {(int)response.StatusCode}.");

            var models = await response.Content.ReadFromJsonAsync<ModelsResponse>(Json, cancellationToken);
            var installed = (models?.Data ?? []).Select(m => m.Id ?? string.Empty).ToList();
            var missing = new[] { _options.ChatModel, _options.EmbeddingModel }
                .Distinct()
                .Where(model => !installed.Any(id => SameModel(id, model)))
                .ToList();

            return missing.Count == 0
                ? Status(true, [], "Conectado.")
                : Status(true, missing, "Faltan modelos: " + string.Join(", ", missing.Select(m => $"ollama pull {m}")));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Status(false, [], $"No se pudo conectar con {_options.BaseUrl}. ¿Está abierto Ollama?");
        }

        AiStatus Status(bool reachable, IReadOnlyList<string> missing, string message) =>
            new(_options.BaseUrl, _options.ChatModel, _options.EmbeddingModel, reachable, missing, message);
    }

    /// <summary>Ollama reports "bge-m3:latest" for a model pulled as "bge-m3".</summary>
    internal static bool SameModel(string installed, string configured) =>
        string.Equals(installed, configured, StringComparison.OrdinalIgnoreCase) ||
        (!configured.Contains(':') && string.Equals(installed, configured + ":latest", StringComparison.OrdinalIgnoreCase));

    private async Task<T> SendAsync<T>(string path, object body, string model, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync(path, body, Json, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new AiUnavailableException(
                $"No se pudo conectar con el servidor de IA en {_options.BaseUrl}. Si usás Ollama, verificá que esté abierto.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AiUnavailableException(
                $"El servidor de IA no respondió en {_options.TimeoutSeconds} segundos.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var detail = await ReadErrorAsync(response, cancellationToken);
                var hint = response.StatusCode == HttpStatusCode.NotFound || detail.Contains("not found", StringComparison.OrdinalIgnoreCase)
                    ? $" Si usás Ollama, instalalo con: ollama pull {model}"
                    : string.Empty;
                throw new AiProviderException($"El servidor de IA respondió {(int)response.StatusCode}: {detail}.{hint}");
            }

            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
                ?? throw new AiProviderException("El servidor de IA devolvió una respuesta vacía.");
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            var error = JsonSerializer.Deserialize<ErrorResponse>(text, Json);
            if (!string.IsNullOrWhiteSpace(error?.Error?.Message))
                return error.Error.Message;
        }
        catch (JsonException)
        {
            // Not JSON: fall back to the raw text.
        }
        return string.IsNullOrWhiteSpace(text) ? response.ReasonPhrase ?? "error" : text.Trim();
    }

    // ---- Wire format (OpenAI-compatible) ----------------------------------------------------

    private sealed record EmbeddingsRequest(string Model, IReadOnlyList<string> Input);
    private sealed record EmbeddingsResponse(List<EmbeddingData>? Data);
    private sealed record EmbeddingData(int Index, float[]? Embedding);

    private sealed record ChatRequest(
        string Model,
        List<ChatRequestMessage> Messages,
        double Temperature,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        [property: JsonPropertyName("reasoning_effort")] string? ReasoningEffort,
        bool Stream);

    private sealed record ChatRequestMessage(string Role, string Content);
    private sealed record ChatResponse(List<ChatChoice>? Choices);
    private sealed record ChatChoice(ChatResponseMessage? Message);
    private sealed record ChatResponseMessage(string? Content);

    private sealed record ModelsResponse(List<ModelData>? Data);
    private sealed record ModelData(string? Id);

    private sealed record ErrorResponse(ErrorBody? Error);
    private sealed record ErrorBody(string? Message);
}
