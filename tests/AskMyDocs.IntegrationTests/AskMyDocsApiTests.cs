using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using AskMyDocs.Core.Answers;
using AskMyDocs.Core.Documents;
using Microsoft.AspNetCore.Mvc;

namespace AskMyDocs.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AskMyDocsApiTests(AskMyDocsApiFactory api)
{
    private readonly HttpClient _client = api.CreateClient();

    private const string LawText =
        """
        Artículo 150. Licencia ordinaria. El trabajador gozará de un período mínimo y continuado de descanso anual remunerado de catorce días corridos cuando la antigüedad en el empleo no exceda de cinco años.

        Artículo 92 bis. El contrato de trabajo por tiempo indeterminado se entenderá celebrado a prueba durante los primeros seis meses de vigencia.
        """;

    private async Task<DocumentInfo> UploadAsync(string fileName, string text)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(file, "file", fileName);

        var response = await _client.PostAsync("/api/documents", form);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentInfo>())!;
    }

    [Fact]
    public async Task The_web_page_swagger_and_health_are_served()
    {
        Assert.Contains("AskMyDocs", await _client.GetStringAsync("/"));
        Assert.Contains("/api/ask", await _client.GetStringAsync("/openapi/v1.json"));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Status_answers_even_when_the_ai_server_is_off()
    {
        var response = await _client.GetAsync("/api/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Uploaded_documents_are_listed_with_their_fragments()
    {
        var document = await UploadAsync($"ley-{Guid.NewGuid():N}.txt", LawText);

        Assert.True(document.ChunkCount >= 1);
        Assert.Equal("test-embeddings", document.EmbeddingModel);

        var list = await _client.GetFromJsonAsync<List<DocumentInfo>>("/api/documents");
        Assert.Contains(list!, d => d.Id == document.Id && d.Name == document.Name);
    }

    [Fact]
    public async Task Answers_cite_the_uploaded_document()
    {
        var document = await UploadAsync($"ley-{Guid.NewGuid():N}.txt", LawText);

        var response = await _client.PostAsJsonAsync("/api/ask",
            new AskRequest("¿Cuántos días de descanso anual corresponden?", [document.Id]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var answer = (await response.Content.ReadFromJsonAsync<AskResponse>())!;
        Assert.Contains("[1]", answer.Answer);
        Assert.True(answer.FoundInformation);
        var cited = Assert.Single(answer.Sources, s => s.Cited);
        Assert.Equal(document.Id, cited.DocumentId);
        Assert.Contains("catorce días", cited.Excerpt);
    }

    [Fact]
    public async Task Only_the_selected_documents_are_searched()
    {
        var law = await UploadAsync($"ley-{Guid.NewGuid():N}.txt", LawText);
        var other = await UploadAsync($"otro-{Guid.NewGuid():N}.txt", "Manual de uso de la cafetera de la oficina.");

        var answer = await (await _client.PostAsJsonAsync("/api/ask", new AskRequest("vacaciones", [other.Id])))
            .Content.ReadFromJsonAsync<AskResponse>();

        Assert.All(answer!.Sources, s => Assert.Equal(other.Id, s.DocumentId));
        Assert.DoesNotContain(answer.Sources, s => s.DocumentId == law.Id);
    }

    [Fact]
    public async Task Without_matching_documents_the_model_is_not_called()
    {
        var callsBefore = api.Chat.Calls.Count;

        var answer = await (await _client.PostAsJsonAsync("/api/ask", new AskRequest("vacaciones", [Guid.NewGuid()])))
            .Content.ReadFromJsonAsync<AskResponse>();

        Assert.Equal(AskService.NoInformationAnswer, answer!.Answer);
        Assert.Empty(answer.Sources);
        Assert.Equal(callsBefore, api.Chat.Calls.Count);
    }

    [Fact]
    public async Task Documents_can_be_deleted()
    {
        var document = await UploadAsync($"borrar-{Guid.NewGuid():N}.txt", LawText);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/documents/{document.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/documents/{document.Id}")).StatusCode);

        var list = await _client.GetFromJsonAsync<List<DocumentInfo>>("/api/documents");
        Assert.DoesNotContain(list!, d => d.Id == document.Id);
    }

    [Fact]
    public async Task Unsupported_files_are_rejected_with_a_clear_message()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "planilla.xlsx");

        var response = await _client.PostAsync("/api/documents", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("Formato no soportado", problem!.Detail);
    }

    [Fact]
    public async Task An_empty_question_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/api/ask", new AskRequest("   "));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
