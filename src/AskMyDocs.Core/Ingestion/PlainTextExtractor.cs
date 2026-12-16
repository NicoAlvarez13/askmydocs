using System.Text;

namespace AskMyDocs.Core.Ingestion;

/// <summary>Plain text and Markdown. Reads UTF-8 (with or without BOM) and UTF-16 with BOM.</summary>
public sealed class PlainTextExtractor : IDocumentTextExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".txt", ".md"];

    public async Task<IReadOnlyList<ExtractedPage>> ExtractAsync(Stream content, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(content, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = await reader.ReadToEndAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(text) ? [] : [new ExtractedPage(null, text)];
    }
}
