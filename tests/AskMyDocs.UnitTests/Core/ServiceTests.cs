using System.Text;
using AskMyDocs.Core.Answers;
using AskMyDocs.Core.Common;
using AskMyDocs.Core.Documents;
using AskMyDocs.Core.Ingestion;
using AskMyDocs.UnitTests.Fakes;

namespace AskMyDocs.UnitTests.Core;

public sealed class IngestionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private readonly HashingEmbeddingClient _embeddings = new();
    private readonly InMemoryDocumentStore _store = new();

    private IngestionService Service(IngestionOptions? options = null, params ExtractedPage[] pages) =>
        new([new FakeExtractor(pages), new PlainTextExtractor()], _embeddings, _store, options ?? new IngestionOptions(), new FakeClock(Now));

    private static MemoryStream Stream(string text = "contenido") => new(Encoding.UTF8.GetBytes(text));

    [Fact]
    public async Task Indexes_a_document_in_batches()
    {
        var pages = Enumerable.Range(1, 5).Select(i => new ExtractedPage(i, $"Contenido de la página {i}.")).ToArray();
        var service = Service(new IngestionOptions { EmbeddingBatchSize = 2 }, pages);

        var document = await service.IngestAsync("C:\\docs\\ley.pdf", "application/pdf", Stream(), 1234, default);

        Assert.Equal("ley.pdf", document.Name);
        Assert.Equal(5, document.PageCount);
        Assert.Equal(5, document.ChunkCount);
        Assert.Equal("fake-embeddings", document.EmbeddingModel);
        Assert.Equal(Now, document.UploadedAt);
        Assert.Equal(new[] { 2, 2, 1 }, _embeddings.BatchSizes);
        Assert.Equal(5, _store.Chunks[document.Id].Count);
        Assert.All(_store.Chunks[document.Id], c => Assert.Equal(64, c.Embedding.Length));
    }

    [Fact]
    public async Task Reads_plain_text_files()
    {
        var document = await Service().IngestAsync("notas.txt", "text/plain", Stream("Primera idea. Segunda idea."), 30, default);

        Assert.Equal(0, document.PageCount);
        Assert.Equal("Primera idea. Segunda idea.", Assert.Single(_store.Chunks[document.Id]).Content);
    }

    [Fact]
    public async Task Rejects_unsupported_formats()
    {
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Service().IngestAsync("planilla.xlsx", null, Stream(), 10, default));

        Assert.Contains(".pdf", error.Message);
        Assert.Empty(_store.Documents);
    }

    [Fact]
    public async Task Rejects_empty_and_oversized_files()
    {
        var service = Service(new IngestionOptions { MaxFileSizeMb = 1 }, new ExtractedPage(1, "texto"));

        await Assert.ThrowsAsync<ValidationException>(() => service.IngestAsync("a.pdf", null, Stream(), 0, default));
        await Assert.ThrowsAsync<ValidationException>(() => service.IngestAsync("a.pdf", null, Stream(), 2 * 1024 * 1024, default));
    }

    [Fact]
    public async Task Explains_when_a_pdf_has_no_text()
    {
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Service(null, new ExtractedPage(1, "   ")).IngestAsync("escaneado.pdf", null, Stream(), 100, default));

        Assert.Contains("OCR", error.Message);
    }
}

public sealed class AskServiceTests
{
    private readonly HashingEmbeddingClient _embeddings = new();
    private readonly FakeChatClient _chat = new();
    private readonly InMemoryDocumentStore _store = new();
    private readonly AskOptions _options = new() { TopK = 3 };

    private AskService Service() => new(_embeddings, _chat, _store, _options);

    private async Task<DocumentInfo> AddDocumentAsync(string name, params string[] chunks)
    {
        var document = new DocumentInfo(Guid.NewGuid(), name, "text/plain", 100, chunks.Length, chunks.Length, _embeddings.ModelName, DateTimeOffset.UtcNow);
        var vectors = await _embeddings.EmbedAsync(chunks, default);
        await _store.AddAsync(document, chunks.Select((c, i) => new ChunkToStore(i, i + 1, c, vectors[i])).ToList(), default);
        return document;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_question_is_rejected(string question)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Service().AskAsync(new AskRequest(question), default));
    }

    [Fact]
    public async Task A_question_that_is_too_long_is_rejected()
    {
        await Assert.ThrowsAsync<ValidationException>(() =>
            Service().AskAsync(new AskRequest(new string('a', _options.MaxQuestionLength + 1)), default));
    }

    [Fact]
    public async Task Without_documents_the_model_is_not_called()
    {
        var response = await Service().AskAsync(new AskRequest("¿Cuántos días de vacaciones?"), default);

        Assert.Equal(AskService.NoInformationAnswer, response.Answer);
        Assert.False(response.FoundInformation);
        Assert.Empty(response.Sources);
        Assert.Empty(_chat.Calls);
    }

    [Fact]
    public async Task Sends_the_most_similar_fragments_and_marks_the_cited_ones()
    {
        await AddDocumentAsync("ley.pdf",
            "Las vacaciones anuales son de catorce días corridos.",
            "El período de prueba es de seis meses.",
            "La jornada de trabajo no puede superar ocho horas diarias.",
            "Texto que no tiene nada que ver con nada.");
        _chat.Answer = "Corresponden catorce días corridos de vacaciones [1].";

        var response = await Service().AskAsync(new AskRequest("¿Cuántos días de vacaciones anuales corresponden?"), default);

        var prompt = Assert.Single(_chat.Calls)[1].Content;
        Assert.Contains("[1] (ley.pdf, page 1)\nLas vacaciones anuales", prompt.Replace("\r\n", "\n"));
        Assert.Equal(3, response.Sources.Count);
        Assert.True(response.FoundInformation);
        Assert.True(response.Sources[0].Cited);
        Assert.Contains("vacaciones", response.Sources[0].Excerpt);
        Assert.All(response.Sources.Skip(1), s => Assert.False(s.Cited));
        Assert.Equal("fake-chat", response.Model);
    }

    [Fact]
    public async Task Searches_only_the_selected_documents()
    {
        var a = await AddDocumentAsync("a.txt", "Vacaciones de catorce días.");
        var b = await AddDocumentAsync("b.txt", "Vacaciones de veintiún días.");

        var response = await Service().AskAsync(new AskRequest("vacaciones", [b.Id]), default);

        Assert.Equal(new[] { b.Id }, _store.LastSearchFilter);
        Assert.All(response.Sources, s => Assert.Equal(b.Id, s.DocumentId));
        Assert.DoesNotContain(response.Sources, s => s.DocumentId == a.Id);
    }

    [Fact]
    public async Task Fragments_below_the_minimum_score_are_ignored()
    {
        await AddDocumentAsync("ley.pdf", "Texto completamente distinto sobre otra cosa.");
        _options.MinScore = 0.99;

        var response = await Service().AskAsync(new AskRequest("¿Cuántos días de vacaciones?"), default);

        Assert.Equal(AskService.NoInformationAnswer, response.Answer);
        Assert.Empty(_chat.Calls);
    }

    [Fact]
    public async Task Removes_the_reasoning_some_models_add()
    {
        await AddDocumentAsync("ley.pdf", "Las vacaciones son de catorce días.");
        _chat.Answer = "<think>Debo buscar en el fragmento 1.</think>Son catorce días [1].";

        var response = await Service().AskAsync(new AskRequest("vacaciones"), default);

        Assert.Equal("Son catorce días [1].", response.Answer);
    }

    [Fact]
    public async Task An_answer_without_citations_is_flagged()
    {
        await AddDocumentAsync("ley.pdf", "Las vacaciones son de catorce días.");
        _chat.Answer = "Los documentos no incluyen esa información.";

        var response = await Service().AskAsync(new AskRequest("¿Cuál es el sueldo mínimo?"), default);

        Assert.False(response.FoundInformation);
        Assert.All(response.Sources, s => Assert.False(s.Cited));
    }
}
