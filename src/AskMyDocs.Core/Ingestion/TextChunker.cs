using System.Text;
using System.Text.RegularExpressions;

namespace AskMyDocs.Core.Ingestion;

/// <summary>Text of one page. Page is null for formats without pages (plain text, Markdown).</summary>
public sealed record ExtractedPage(int? Page, string Text);

public sealed record TextChunk(int Index, int? Page, string Content);

/// <summary>
/// Splits pages into fragments of up to <see cref="MaxChars"/> characters, cutting at sentence or paragraph
/// boundaries whenever possible. Consecutive fragments share up to <see cref="OverlapChars"/> characters,
/// so an idea that falls on a boundary is still found whole in one of them. Fragments never cross pages,
/// which keeps page citations exact.
/// </summary>
public sealed partial class TextChunker
{
    public TextChunker(int maxChars = 1200, int overlapChars = 200)
    {
        if (maxChars < 100)
            throw new ArgumentOutOfRangeException(nameof(maxChars), "Chunks must allow at least 100 characters.");
        if (overlapChars < 0 || overlapChars >= maxChars / 2)
            throw new ArgumentOutOfRangeException(nameof(overlapChars), "The overlap must be between 0 and half the chunk size.");

        MaxChars = maxChars;
        OverlapChars = overlapChars;
    }

    public int MaxChars { get; }
    public int OverlapChars { get; }

    public IReadOnlyList<TextChunk> Split(IReadOnlyList<ExtractedPage> pages)
    {
        var chunks = new List<TextChunk>();

        foreach (var page in pages)
        {
            var units = SplitIntoUnits(Normalize(page.Text));
            var current = new List<string>();
            var currentLength = 0;

            foreach (var unit in units)
            {
                if (currentLength > 0 && currentLength + 1 + unit.Length > MaxChars)
                {
                    chunks.Add(new TextChunk(chunks.Count, page.Page, string.Join(' ', current)));
                    current = TakeOverlap(current);
                    currentLength = Length(current);

                    // If the overlap plus the new unit still does not fit, start clean.
                    if (currentLength > 0 && currentLength + 1 + unit.Length > MaxChars)
                    {
                        current.Clear();
                        currentLength = 0;
                    }
                }

                current.Add(unit);
                currentLength = Length(current);
            }

            if (current.Count > 0)
                chunks.Add(new TextChunk(chunks.Count, page.Page, string.Join(' ', current)));
        }

        return chunks;
    }

    /// <summary>Trailing units of the previous chunk that fit in the overlap.</summary>
    private List<string> TakeOverlap(List<string> previous)
    {
        var overlap = new List<string>();
        var length = 0;
        for (var i = previous.Count - 1; i >= 0; i--)
        {
            var added = previous[i].Length + (overlap.Count > 0 ? 1 : 0);
            if (length + added > OverlapChars) break;
            overlap.Insert(0, previous[i]);
            length += added;
        }
        return overlap;
    }

    private static int Length(List<string> units) =>
        units.Count == 0 ? 0 : units.Sum(u => u.Length) + units.Count - 1;

    /// <summary>Sentences and paragraphs; anything longer than a chunk is cut at word boundaries.</summary>
    private IEnumerable<string> SplitIntoUnits(string text)
    {
        foreach (var paragraph in ParagraphBreak().Split(text))
        {
            foreach (var raw in SentenceEnd().Split(paragraph))
            {
                var sentence = Whitespace().Replace(raw, " ").Trim();
                if (sentence.Length == 0) continue;

                if (sentence.Length <= MaxChars)
                {
                    yield return sentence;
                    continue;
                }

                foreach (var piece in SplitByWords(sentence))
                    yield return piece;
            }
        }
    }

    private IEnumerable<string> SplitByWords(string text)
    {
        var builder = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length > MaxChars)
            {
                if (builder.Length > 0) { yield return builder.ToString(); builder.Clear(); }
                for (var i = 0; i < word.Length; i += MaxChars)
                    yield return word.Substring(i, Math.Min(MaxChars, word.Length - i));
                continue;
            }

            if (builder.Length > 0 && builder.Length + 1 + word.Length > MaxChars)
            {
                yield return builder.ToString();
                builder.Clear();
            }

            if (builder.Length > 0) builder.Append(' ');
            builder.Append(word);
        }

        if (builder.Length > 0)
            yield return builder.ToString();
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Replace(' ', ' ').Trim();

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex ParagraphBreak();

    // Cut after ., !, ?, ; or : followed by whitespace. Abbreviations like "Art. 150" may be split,
    // which is harmless: the overlap keeps the pieces together in the next fragment.
    [GeneratedRegex(@"(?<=[.!?;:])\s+")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
