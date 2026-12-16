using AskMyDocs.Core.Answers;
using AskMyDocs.Core.Common;
using AskMyDocs.Core.Documents;
using AskMyDocs.Core.Ingestion;
using AskMyDocs.Infrastructure.Ai;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace AskMyDocs.Api.Endpoints;

public static class Endpoints
{
    public static IEndpointRouteBuilder MapAskMyDocsEndpoints(this IEndpointRouteBuilder app)
    {
        var documents = app.MapGroup("/api/documents").WithTags("Documents");

        documents.MapGet("/", async (IDocumentStore store, CancellationToken ct) =>
                TypedResults.Ok(await store.ListAsync(ct)))
            .WithSummary("Lists the uploaded documents, newest first.");

        documents.MapPost("/", async Task<Created<DocumentInfo>> (IFormFile file, IngestionService ingestion, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                var document = await ingestion.IngestAsync(file.FileName, file.ContentType, stream, file.Length, ct);
                return TypedResults.Created($"/api/documents/{document.Id}", document);
            })
            .DisableAntiforgery()
            .WithSummary("Uploads a PDF, TXT or MD file, splits it into fragments and indexes them for search.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        documents.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, IDocumentStore store, CancellationToken ct) =>
                await store.DeleteAsync(id, ct)
                    ? TypedResults.NoContent()
                    : throw new NotFoundException("El documento no existe."))
            .WithSummary("Deletes a document and its fragments.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapPost("/api/ask", async ([FromBody] AskRequest request, AskService ask, CancellationToken ct) =>
                TypedResults.Ok(await ask.AskAsync(request, ct)))
            .WithTags("Questions")
            .WithSummary("Answers a question using only the uploaded documents, citing the fragments used.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/api/status", async (OpenAiCompatibleClient ai, CancellationToken ct) =>
                TypedResults.Ok(await ai.GetStatusAsync(ct)))
            .WithTags("Status")
            .WithSummary("Checks that the AI server answers and that the configured models are installed.");

        return app;
    }
}
