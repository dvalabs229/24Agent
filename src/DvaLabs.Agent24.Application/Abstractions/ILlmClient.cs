namespace DvaLabs.Agent24.Application.Abstractions;

public enum LlmRole { User, Assistant, Tool }

public sealed record LlmToolDefinition(string Name, string Description, string JsonSchema);

public sealed record LlmToolCall(string Id, string Name, string ArgumentsJson);

public sealed record LlmMessage(
    LlmRole Role,
    string? Content,
    IReadOnlyList<LlmToolCall>? ToolCalls = null,
    string? ToolCallId = null);

/// <param name="SystemPrompt">Partie stable du prompt en premier (compatible prompt caching).</param>
public sealed record LlmRequest(
    string SystemPrompt,
    IReadOnlyList<LlmMessage> Messages,
    IReadOnlyList<LlmToolDefinition>? Tools = null,
    int MaxTokens = 1024,
    double? Temperature = null);

public sealed record LlmUsage(int InputTokens, int OutputTokens, int CachedInputTokens = 0);

public sealed record LlmResponse(
    string? Text,
    IReadOnlyList<LlmToolCall> ToolCalls,
    LlmUsage Usage,
    string? StopReason);

/// <summary>Contrat unique pour tous les fournisseurs LLM (OpenRouter en dev, Claude en prod).</summary>
public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default);
}
