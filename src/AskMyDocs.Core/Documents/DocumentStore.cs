namespace AskMyDocs.Core.Documents;

public sealed record DocumentInfo(
    Guid Id,
    string Name,
    string ContentType,
    long SizeBytes,
    int PageCount,
    int ChunkCount,
    string EmbeddingModel,
    DateTimeOffset UploadedAt);

/// <summary>A fragment of a document, ready to be saved with its vector.</summary>
public sealed record ChunkToStore(int Index, int? Page, string Content, float[] Embedding);

/// <summary>A fragment found by the similarity search. Score goes from -1 to 1; higher is more similar.</summary>
public sealed record SearchHit(Guid DocumentId, string DocumentName, int? Page, int ChunkIndex, string Content, double Score);

public interface IDocumentStore
{
    Task AddAsync(DocumentInfo document, IReadOnlyList<ChunkToStore> chunks, CancellationToken cancellationToken);
    Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the fragments closest to the query vector, among documents indexed with the same embedding model.
    /// When documentIds is given, only those documents are searched.
    /// </summary>
    Task<IReadOnlyList<SearchHit>> SearchAsync(
        float[] queryEmbedding,
        string embeddingModel,
        IReadOnlyCollection<Guid>? documentIds,
        int top,
        CancellationToken cancellationToken);
}
