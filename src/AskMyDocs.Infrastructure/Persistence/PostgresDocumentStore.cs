using AskMyDocs.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace AskMyDocs.Infrastructure.Persistence;

/// <summary>Stores documents and fragments in PostgreSQL and searches them with pgvector's cosine distance.</summary>
public sealed class PostgresDocumentStore(AppDbContext db) : IDocumentStore
{
    public async Task AddAsync(DocumentInfo document, IReadOnlyList<ChunkToStore> chunks, CancellationToken cancellationToken)
    {
        db.Documents.Add(new DocumentEntity
        {
            Id = document.Id,
            Name = document.Name,
            ContentType = document.ContentType,
            SizeBytes = document.SizeBytes,
            PageCount = document.PageCount,
            ChunkCount = document.ChunkCount,
            EmbeddingModel = document.EmbeddingModel,
            UploadedAt = document.UploadedAt,
            Chunks = chunks.Select(c => new ChunkEntity
            {
                Id = Guid.NewGuid(),
                DocumentId = document.Id,
                Index = c.Index,
                Page = c.Page,
                Content = c.Content,
                Embedding = new Vector(c.Embedding)
            }).ToList()
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken cancellationToken) =>
        await db.Documents
            .AsNoTracking()
            .OrderByDescending(d => d.UploadedAt)
            .Select(d => new DocumentInfo(
                d.Id, d.Name, d.ContentType, d.SizeBytes, d.PageCount, d.ChunkCount, d.EmbeddingModel, d.UploadedAt))
            .ToListAsync(cancellationToken);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Documents.Where(d => d.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        float[] queryEmbedding,
        string embeddingModel,
        IReadOnlyCollection<Guid>? documentIds,
        int top,
        CancellationToken cancellationToken)
    {
        var query = new Vector(queryEmbedding);
        var chunks = db.Chunks.AsNoTracking().Where(c => c.Document.EmbeddingModel == embeddingModel);

        if (documentIds is { Count: > 0 })
        {
            var ids = documentIds.ToList();
            chunks = chunks.Where(c => ids.Contains(c.DocumentId));
        }

        var rows = await chunks
            .OrderBy(c => c.Embedding.CosineDistance(query))
            .Take(top)
            .Select(c => new
            {
                c.DocumentId,
                DocumentName = c.Document.Name,
                c.Page,
                c.Index,
                c.Content,
                Distance = c.Embedding.CosineDistance(query)
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new SearchHit(r.DocumentId, r.DocumentName, r.Page, r.Index, r.Content, 1 - r.Distance))
            .ToList();
    }
}
