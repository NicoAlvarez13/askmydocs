using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace AskMyDocs.Infrastructure.Persistence;

public sealed class DocumentEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int PageCount { get; set; }
    public int ChunkCount { get; set; }
    public string EmbeddingModel { get; set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; set; }
    public List<ChunkEntity> Chunks { get; set; } = [];
}

public sealed class ChunkEntity
{
    public Guid Id { get; set; }
    public Guid DocumentId { get; set; }
    public DocumentEntity Document { get; set; } = null!;
    public int Index { get; set; }
    public int? Page { get; set; }
    public string Content { get; set; } = string.Empty;
    public Vector Embedding { get; set; } = null!;
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<DocumentEntity> Documents => Set<DocumentEntity>();
    public DbSet<ChunkEntity> Chunks => Set<ChunkEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<DocumentEntity>(document =>
        {
            document.ToTable("documents");
            document.HasKey(d => d.Id);
            document.Property(d => d.Id).ValueGeneratedNever();
            document.Property(d => d.Name).HasMaxLength(200).IsRequired();
            document.Property(d => d.ContentType).HasMaxLength(200).IsRequired();
            document.Property(d => d.EmbeddingModel).HasMaxLength(200).IsRequired();
            document.HasMany(d => d.Chunks).WithOne(c => c.Document).HasForeignKey(c => c.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChunkEntity>(chunk =>
        {
            chunk.ToTable("chunks");
            chunk.HasKey(c => c.Id);
            chunk.Property(c => c.Id).ValueGeneratedNever();
            chunk.Property(c => c.Content).IsRequired();

            // No fixed dimension: each embedding model has its own size, and documents remember
            // which model indexed them. Exact search is fast enough for thousands of fragments;
            // an HNSW index can be added once a single model is chosen.
            chunk.Property(c => c.Embedding).HasColumnType("vector").IsRequired();
            chunk.HasIndex(c => new { c.DocumentId, c.Index }).IsUnique();
        });
    }
}
