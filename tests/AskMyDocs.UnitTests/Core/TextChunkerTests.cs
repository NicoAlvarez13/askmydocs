using AskMyDocs.Core.Ingestion;

namespace AskMyDocs.UnitTests.Core;

public sealed class TextChunkerTests
{
    private static string Sentence(int i) => $"Esta es la oración número {i} del documento de prueba.";

    [Fact]
    public void Short_text_becomes_a_single_chunk_with_its_page()
    {
        var chunks = new TextChunker(200, 40).Split([new ExtractedPage(3, "Hola.   Esto es   corto.")]);

        var chunk = Assert.Single(chunks);
        Assert.Equal(0, chunk.Index);
        Assert.Equal(3, chunk.Page);
        Assert.Equal("Hola. Esto es corto.", chunk.Content);
    }

    [Fact]
    public void Long_text_is_split_without_exceeding_the_maximum()
    {
        var text = string.Join(" ", Enumerable.Range(1, 60).Select(Sentence));
        var chunks = new TextChunker(300, 60).Split([new ExtractedPage(1, text)]);

        Assert.True(chunks.Count > 5);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 300, $"Chunk of {c.Content.Length} characters"));
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.Index));
    }

    [Fact]
    public void Chunks_are_cut_at_sentence_boundaries()
    {
        var text = string.Join(" ", Enumerable.Range(1, 30).Select(Sentence));
        var chunks = new TextChunker(300, 60).Split([new ExtractedPage(1, text)]);

        Assert.All(chunks, c => Assert.EndsWith(".", c.Content));
        Assert.All(chunks, c => Assert.StartsWith("Esta es", c.Content));
    }

    [Fact]
    public void Consecutive_chunks_share_an_overlap()
    {
        var text = string.Join(" ", Enumerable.Range(1, 30).Select(Sentence));
        var chunks = new TextChunker(300, 60).Split([new ExtractedPage(1, text)]);

        for (var i = 1; i < chunks.Count; i++)
        {
            var lastSentenceOfPrevious = chunks[i - 1].Content[(chunks[i - 1].Content.LastIndexOf("Esta es", StringComparison.Ordinal))..];
            Assert.StartsWith(lastSentenceOfPrevious, chunks[i].Content);
        }
    }

    [Fact]
    public void Text_without_punctuation_is_split_by_words()
    {
        var text = string.Join(" ", Enumerable.Repeat("palabra", 200));
        var chunks = new TextChunker(150, 30).Split([new ExtractedPage(null, text)]);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 150));
        Assert.All(chunks, c => Assert.DoesNotContain("  ", c.Content));
    }

    [Fact]
    public void Chunks_never_cross_pages_and_empty_pages_are_skipped()
    {
        var chunks = new TextChunker(200, 40).Split(
        [
            new ExtractedPage(1, "Primera página."),
            new ExtractedPage(2, "   "),
            new ExtractedPage(3, "Tercera página.")
        ]);

        Assert.Equal(2, chunks.Count);
        Assert.Equal(1, chunks[0].Page);
        Assert.Equal(3, chunks[1].Page);
        Assert.Equal(1, chunks[1].Index);
    }

    [Fact]
    public void Paragraph_breaks_and_line_breaks_become_single_spaces()
    {
        var chunks = new TextChunker(500, 50).Split([new ExtractedPage(1, "Título\r\n\r\nPrimer párrafo\ncontinúa acá.\n\n\nSegundo párrafo.")]);

        Assert.Equal("Título Primer párrafo continúa acá. Segundo párrafo.", Assert.Single(chunks).Content);
    }

    [Theory]
    [InlineData(50, 10)]
    [InlineData(300, 150)]
    [InlineData(300, -1)]
    public void Rejects_invalid_settings(int maxChars, int overlap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextChunker(maxChars, overlap));
    }
}
