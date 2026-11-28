namespace DvaLabs.Agent24.Application.Abstractions;

public enum EmbeddingInputKind { Document, Query }

/// <summary>
/// Génère des embeddings. Le modèle et la dimension sont stockés avec chaque vecteur :
/// changer de modèle impose de ré-indexer toute la base de connaissance.
/// </summary>
public interface IEmbeddingGenerator
{
    string Model { get; }
    int Dimensions { get; }

    Task<IReadOnlyList<float[]>> GenerateAsync(
        IReadOnlyList<string> inputs, EmbeddingInputKind kind, CancellationToken ct = default);
}
