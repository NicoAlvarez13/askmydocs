using AskMyDocs.Core.Common;
using AskMyDocs.Core.Ingestion;
using UglyToad.PdfPig;

namespace AskMyDocs.Infrastructure.Extraction;

/// <summary>Reads the text of each PDF page with PdfPig, keeping page numbers for citations.</summary>
public sealed class PdfTextExtractor : IDocumentTextExtractor
{
    public IReadOnlyCollection<string> Extensions { get; } = [".pdf"];

    public async Task<IReadOnlyList<ExtractedPage>> ExtractAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);

        try
        {
            using var pdf = PdfDocument.Open(buffer.ToArray());
            var pages = new List<ExtractedPage>(pdf.NumberOfPages);

            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = string.Join(' ', page.GetWords().Select(w => w.Text));
                if (!string.IsNullOrWhiteSpace(text))
                    pages.Add(new ExtractedPage(page.Number, text));
            }

            return pages;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ValidationException(
                "No se pudo leer el PDF. Puede estar dañado o protegido con contraseña.");
        }
    }
}
