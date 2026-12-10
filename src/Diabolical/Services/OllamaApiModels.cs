using System.Text.Json.Serialization;

namespace Diabolical.Services;

/// <summary>
/// Wire shapes for Ollama's /api/generate endpoint. Internal — callers only see
/// OllamaVisionService and the Diabolical.Models types.
/// </summary>
internal class OllamaGenerateRequest
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("prompt")]
    public string Prompt { get; set; } = string.Empty;

    [JsonPropertyName("images")]
    public List<string> Images { get; set; } = new();

    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    [JsonPropertyName("options")]
    public OllamaGenerateOptions Options { get; set; } = new();

    /// <summary>
    /// Always false: thinking-capable models (qwen3-vl) otherwise spend thousands of tokens
    /// reasoning before answering. That's slow, and on a large capture it can use up the
    /// context window so the run ends (done_reason "length") with an empty response and
    /// all the output in the thinking field. Extraction is a transcription task.
    /// </summary>
    [JsonPropertyName("think")]
    public bool Think { get; set; }
}

/// <summary>
/// Per-request model options. Without an explicit num_ctx, Ollama runs at its default
/// context window (2048-4096 tokens depending on version) — too small for our ~2k-token
/// extraction prompt plus a tooltip screenshot's vision tokens, and Ollama truncates
/// silently when it overflows, making the model appear to ignore instructions or miss
/// parts of the image. Temperature 0 keeps extraction output deterministic.
/// </summary>
internal class OllamaGenerateOptions
{
    [JsonPropertyName("num_ctx")]
    public int NumCtx { get; set; } = 8192;

    [JsonPropertyName("temperature")]
    public double Temperature { get; set; }
}

internal class OllamaGenerateResponse
{
    [JsonPropertyName("response")]
    public string? Response { get; set; }

    /// <summary>The model's reasoning, separate from the answer. Only read to explain an empty response.</summary>
    [JsonPropertyName("thinking")]
    public string? Thinking { get; set; }

    /// <summary>Why generation stopped, e.g. "stop" or "length" (hit the token/context limit).</summary>
    [JsonPropertyName("done_reason")]
    public string? DoneReason { get; set; }
}

/// <summary>Wire shape for Ollama's /api/tags endpoint (lists locally-pulled models).</summary>
internal class OllamaTagsResponse
{
    [JsonPropertyName("models")]
    public List<OllamaTagModel>? Models { get; set; }
}

internal class OllamaTagModel
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }
}
