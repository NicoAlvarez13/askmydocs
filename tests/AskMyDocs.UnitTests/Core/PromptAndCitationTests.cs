using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Answers;
using AskMyDocs.Core.Documents;

namespace AskMyDocs.UnitTests.Core;

public sealed class PromptBuilderTests
{
    private static readonly SearchHit[] Hits =
    [
        new(Guid.NewGuid(), "ley.pdf", 12, 4, "Las vacaciones son de 14 días.", 0.9),
        new(Guid.NewGuid(), "notas.txt", null, 0, "Texto sin páginas.", 0.7)
    ];

    [Fact]
    public void Starts_with_the_rules_as_system_message()
    {
        var messages = PromptBuilder.Build("¿Cuántos días?", Hits);

        Assert.Equal(2, messages.Count);
        Assert.Equal(ChatRoles.System, messages[0].Role);
        Assert.Contains("ONLY", messages[0].Content);
        Assert.Contains("[1]", messages[0].Content);
    }

    [Fact]
    public void Numbers_each_excerpt_with_its_document_and_page()
    {
        var user = PromptBuilder.Build("¿Cuántos días?", Hits)[1];

        Assert.Equal(ChatRoles.User, user.Role);
        Assert.Contains("[1] (ley.pdf, page 12)\nLas vacaciones son de 14 días.", user.Content.Replace("\r\n", "\n"));
        Assert.Contains("[2] (notas.txt)\nTexto sin páginas.", user.Content.Replace("\r\n", "\n"));
        Assert.EndsWith("Question: ¿Cuántos días?", user.Content.TrimEnd());
    }
}

public sealed class CitationParserTests
{
    [Theory]
    [InlineData("Son 14 días [1].", "1")]
    [InlineData("Ver [2] y también [1].", "2,1")]
    [InlineData("Dos fuentes [1][3].", "1,3")]
    [InlineData("Agrupadas [1, 2] y [2].", "1,2")]
    [InlineData("Fuera de rango [7] y [0].", "")]
    [InlineData("Sin citas.", "")]
    public void Reads_cited_numbers_in_order(string answer, string expected)
    {
        var cited = CitationParser.Parse(answer, excerptCount: 3);
        Assert.Equal(expected, string.Join(",", cited));
    }

    [Fact]
    public void Removes_thinking_blocks()
    {
        Assert.Equal("Respuesta final [1].", CitationParser.StripThinking("<think>razono...\nmucho</think>\nRespuesta final [1]."));
    }
}
