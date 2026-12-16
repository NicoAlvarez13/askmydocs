using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Common;
using AskMyDocs.Core.Documents;

namespace AskMyDocs.Core.Ingestion;

/// <summary>Reads the text of one file format.</summary>
public interface IDocumentTextExtractor
{
    /// <summary>Lower-case extensions with the dot, for example ".pdf".</summary>
    IReadOnlyCollection<string> Extensions { get; }

    Task<IReadOnlyList<ExtractedPage>> ExtractAsync(Stream content, CancellationToken cancellationToken);
}

public sealed class IngestionOptions
{
    public int MaxFileSizeMb { get; set; } = 25;
    public int ChunkSize { get; set; } = 1200;
    public int ChunkOverlap { get; set; } = 200;
    public int EmbeddingBatchSize { get; set; } = 16;

    public long MaxFileSizeBytes => MaxFileSizeMb * 1024L * 1024L;
}

/// <summary>
/// Turns an uploaded file into searchable fragments: extract the text, split it,
/// compute one vector per fragment and save everything.
/// </summary>
public sealed class IngestionService(
    IEnumerable<IDocumentTextExtractor> extractors,
    IEmbeddingClient embeddings,
    IDocumentStore store,
    IngestionOptions options,
    TimeProvider clock)
{
    private readonly TextChunker _chunker = new(options.ChunkSize, options.ChunkOverlap);

    public IReadOnlyCollection<string> SupportedExtensions =>
        extractors.SelectMany(e => e.Extensions).Distinct().Order().ToList();

    public async Task<DocumentInfo> IngestAsync(
        string fileName, string? contentType, Stream content, long sizeBytes, CancellationToken cancellationToken)
    {
        // Some browsers send the full path; keep only the file name, whatever the separator.
        var name = (fileName ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..].Trim();
        if (name.Length == 0)
            throw new ValidationException("El archivo no tiene nombre.");
        if (name.Length > 200)
            throw new ValidationException("El nombre del archivo puede tener hasta 200 caracteres.");
        if (sizeBytes <= 0)
            throw new ValidationException("El archivo está vacío.");
        if (sizeBytes > options.MaxFileSizeBytes)
            throw new ValidationException($"El archivo supera el máximo de {options.MaxFileSizeMb} MB.");

        var extension = Path.GetExtension(name).ToLowerInvariant();
        var extractor = extractors.FirstOrDefault(e => e.Extensions.Contains(extension))
            ?? throw new ValidationException(
                $"Formato no soportado. Se aceptan: {string.Join(", ", SupportedExtensions)}.");

        var pages = await extractor.ExtractAsync(content, cancellationToken);
        var chunks = _chunker.Split(pages);
        if (chunks.Count == 0)
            throw new ValidationException(
                "No se encontró texto en el archivo. Si es un PDF escaneado, primero hay que pasarlo por OCR.");

        var vectors = new List<float[]>(chunks.Count);
        foreach (var batch in chunks.Chunk(Math.Max(1, options.EmbeddingBatchSize)))
        {
            var result = await embeddings.EmbedAsync(batch.Select(c => c.Content).ToList(), cancellationToken);
            if (result.Count != batch.Length)
                throw new AiProviderException(
                    $"El modelo de embeddings devolvió {result.Count} vectores para {batch.Length} fragmentos.");
            vectors.AddRange(result);
        }

        var document = new DocumentInfo(
            Id: Guid.NewGuid(),
            Name: name,
            ContentType: string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes: sizeBytes,
            PageCount: pages.Count(p => p.Page.HasValue),
            ChunkCount: chunks.Count,
            EmbeddingModel: embeddings.ModelName,
            UploadedAt: clock.GetUtcNow());

        var toStore = chunks.Select((c, i) => new ChunkToStore(c.Index, c.Page, c.Content, vectors[i])).ToList();
        await store.AddAsync(document, toStore, cancellationToken);
        return document;
    }
}
