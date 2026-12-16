using System.Diagnostics;
using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Common;
using AskMyDocs.Core.Documents;

namespace AskMyDocs.Core.Answers;

public sealed record AskRequest(string Question, IReadOnlyList<Guid>? DocumentIds = null);

public sealed record Citation(
    int Number,
    Guid DocumentId,
    string DocumentName,
    int? Page,
    string Excerpt,
    double Score,
    bool Cited);

public sealed record AskResponse(
    string Answer,
    bool FoundInformation,
    IReadOnlyList<Citation> Sources,
    string Model,
    long ElapsedMilliseconds);

public sealed class AskOptions
{
    /// <summary>How many fragments are given to the model.</summary>
    public int TopK { get; set; } = 5;

    /// <summary>Fragments less similar than this (0 to 1) are not used. 0 keeps them all.</summary>
    public double MinScore { get; set; } = 0.0;

    public int MaxQuestionLength { get; set; } = 1000;
}

/// <summary>
/// Retrieval-augmented generation: find the fragments most similar to the question,
/// give them to the model with strict rules, and return the answer with its sources.
/// </summary>
public sealed class AskService(
    IEmbeddingClient embeddings,
    IChatClient chat,
    IDocumentStore store,
    AskOptions options)
{
    public const string NoInformationAnswer =
        "No encontré información sobre eso en los documentos cargados.";

    public async Task<AskResponse> AskAsync(AskRequest request, CancellationToken cancellationToken)
    {
        var question = request?.Question?.Trim() ?? string.Empty;
        if (question.Length == 0)
            throw new ValidationException("Escribí una pregunta.");
        if (question.Length > options.MaxQuestionLength)
            throw new ValidationException($"La pregunta puede tener hasta {options.MaxQuestionLength} caracteres.");

        var stopwatch = Stopwatch.StartNew();

        var queryVector = (await embeddings.EmbedAsync([question], cancellationToken)).Single();
        var hits = (await store.SearchAsync(
                queryVector, embeddings.ModelName, request!.DocumentIds, Math.Max(1, options.TopK), cancellationToken))
            .Where(h => h.Score >= options.MinScore)
            .ToList();

        // Nothing relevant: answer without calling the model, so it has no chance to make something up.
        if (hits.Count == 0)
            return new AskResponse(NoInformationAnswer, false, [], chat.ModelName, stopwatch.ElapsedMilliseconds);

        var answer = CitationParser.StripThinking(
            await chat.CompleteAsync(PromptBuilder.Build(question, hits), cancellationToken));

        var cited = CitationParser.Parse(answer, hits.Count);
        var sources = hits
            .Select((hit, i) => new Citation(
                Number: i + 1,
                DocumentId: hit.DocumentId,
                DocumentName: hit.DocumentName,
                Page: hit.Page,
                Excerpt: hit.Content,
                Score: Math.Round(hit.Score, 3),
                Cited: cited.Contains(i + 1)))
            .ToList();

        return new AskResponse(
            answer.Length > 0 ? answer : NoInformationAnswer,
            FoundInformation: cited.Count > 0,
            sources,
            chat.ModelName,
            stopwatch.ElapsedMilliseconds);
    }
}
