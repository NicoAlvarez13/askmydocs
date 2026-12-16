using System.Text;
using System.Text.RegularExpressions;
using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Documents;

namespace AskMyDocs.Core.Answers;

/// <summary>
/// Builds the conversation sent to the model: strict rules in the system message, and the numbered
/// fragments plus the question in the user message. The numbers are what the model cites as [1], [2]...
/// </summary>
public static class PromptBuilder
{
    public const string SystemPrompt =
        """
        You are a document assistant. Answer the user's question using ONLY the numbered excerpts provided.

        Rules:
        1. Use only information that appears in the excerpts. Do not use outside knowledge.
        2. After each statement, cite the excerpt it comes from with its number in square brackets, like [1] or [2][3].
        3. If the excerpts do not contain the answer, say clearly that the documents do not include that information. Do not guess.
        4. Never invent numbers, dates, names, article numbers or amounts.
        5. Answer in the same language as the question, in clear and short sentences. Use a list when there are several items.
        """;

    public static IReadOnlyList<ChatMessage> Build(string question, IReadOnlyList<SearchHit> excerpts)
    {
        var user = new StringBuilder();
        user.AppendLine("Excerpts:");
        user.AppendLine();

        for (var i = 0; i < excerpts.Count; i++)
        {
            var hit = excerpts[i];
            var location = hit.Page is int page ? $"{hit.DocumentName}, page {page}" : hit.DocumentName;
            user.AppendLine($"[{i + 1}] ({location})");
            user.AppendLine(hit.Content);
            user.AppendLine();
        }

        user.AppendLine($"Question: {question.Trim()}");

        return
        [
            new ChatMessage(ChatRoles.System, SystemPrompt),
            new ChatMessage(ChatRoles.User, user.ToString())
        ];
    }
}

/// <summary>Reads the [n] references in an answer.</summary>
public static partial class CitationParser
{
    /// <summary>Excerpt numbers cited in the answer, in order of first appearance, ignoring numbers out of range.</summary>
    public static IReadOnlyList<int> Parse(string answer, int excerptCount)
    {
        var numbers = new List<int>();
        foreach (Match match in CitationGroup().Matches(answer))
        {
            foreach (var part in match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out var n) && n >= 1 && n <= excerptCount && !numbers.Contains(n))
                    numbers.Add(n);
            }
        }
        return numbers;
    }

    /// <summary>Removes reasoning blocks that some local models write before the answer.</summary>
    public static string StripThinking(string answer) => ThinkingBlock().Replace(answer, string.Empty).Trim();

    [GeneratedRegex(@"\[(\d+(?:\s*,\s*\d+)*)\]")]
    private static partial Regex CitationGroup();

    [GeneratedRegex(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase)]
    private static partial Regex ThinkingBlock();
}
