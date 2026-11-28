namespace DvaLabs.Agent24.Infrastructure.Options;

public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>"OpenAiCompatible" (OpenRouter en dev) ou "Anthropic" (prod).</summary>
    public string Provider { get; set; } = "OpenAiCompatible";
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";
    public string Model { get; set; } = string.Empty;
    /// <summary>Fournie par les secrets (Codespaces / user-secrets), jamais dans le dépôt.</summary>
    public string ApiKey { get; set; } = string.Empty;
}

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embeddings";

    public string Provider { get; set; } = "Voyage";
    public string Model { get; set; } = string.Empty;
    public int Dimensions { get; set; }
    public string ApiKey { get; set; } = string.Empty;
}
