using System.Net;
using System.Text;
using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Documents;
using AskMyDocs.Core.Ingestion;

namespace AskMyDocs.UnitTests.Fakes;

/// <summary>
/// Deterministic "embeddings": each word adds weight to one of 64 buckets. Texts that share words
/// end up close, which is enough to test retrieval without a real model.
/// </summary>
public sealed class HashingEmbeddingClient(string modelName = "fake-embeddings") : IEmbeddingClient
{
    public string ModelName { get; } = modelName;
    public List<int> BatchSizes { get; } = [];

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken cancellationToken)
    {
        BatchSizes.Add(inputs.Count);
        return Task.FromResult<IReadOnlyList<float[]>>(inputs.Select(Embed).ToList());
    }

    public static float[] Embed(string text)
    {
        var vector = new float[64];
        foreach (var word in text.ToLowerInvariant().Split([' ', '.', ',', '?', '¿', ':', ';', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var hash = 17;
            foreach (var c in word) hash = unchecked(hash * 31 + c);
            vector[Math.Abs(hash % 64)] += 1;
        }
        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        return norm == 0 ? vector : vector.Select(v => v / norm).ToArray();
    }
}

public sealed class FakeChatClient(string answer = "La respuesta está en el documento [1].") : IChatClient
{
    public string Answer { get; set; } = answer;
    public string ModelName => "fake-chat";
    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

    public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        Calls.Add(messages);
        return Task.FromResult(Answer);
    }
}

public sealed class InMemoryDocumentStore : IDocumentStore
{
    public List<DocumentInfo> Documents { get; } = [];
    public Dictionary<Guid, List<ChunkToStore>> Chunks { get; } = [];
    public IReadOnlyCollection<Guid>? LastSearchFilter { get; private set; }

    public Task AddAsync(DocumentInfo document, IReadOnlyList<ChunkToStore> chunks, CancellationToken cancellationToken)
    {
        Documents.Add(document);
        Chunks[document.Id] = chunks.ToList();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DocumentInfo>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentInfo>>(Documents.ToList());

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Documents.RemoveAll(d => d.Id == id) > 0 && Chunks.Remove(id));

    public Task<IReadOnlyList<SearchHit>> SearchAsync(
        float[] queryEmbedding, string embeddingModel, IReadOnlyCollection<Guid>? documentIds, int top, CancellationToken cancellationToken)
    {
        LastSearchFilter = documentIds;
        var hits = Documents
            .Where(d => d.EmbeddingModel == embeddingModel && (documentIds is null || documentIds.Count == 0 || documentIds.Contains(d.Id)))
            .SelectMany(d => Chunks[d.Id].Select(c => new SearchHit(d.Id, d.Name, c.Page, c.Index, c.Content, Cosine(queryEmbedding, c.Embedding))))
            .OrderByDescending(h => h.Score)
            .Take(top)
            .ToList();
        return Task.FromResult<IReadOnlyList<SearchHit>>(hits);
    }

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }
}

/// <summary>Pretends to read a file and returns the given pages.</summary>
public sealed class FakeExtractor(params ExtractedPage[] pages) : IDocumentTextExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".pdf"];

    public Task<IReadOnlyList<ExtractedPage>> ExtractAsync(Stream content, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ExtractedPage>>(pages);
}

public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>Records HTTP requests and answers them with a canned response.</summary>
public sealed class FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        return respond(request);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
