using System.Net;
using System.Text;
using System.Text.Json;
using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Common;
using AskMyDocs.Core.Ingestion;
using AskMyDocs.Infrastructure.Ai;
using AskMyDocs.UnitTests.Fakes;

namespace AskMyDocs.UnitTests.Infrastructure;

public sealed class OpenAiCompatibleClientTests
{
    private static readonly AiOptions Options = new()
    {
        BaseUrl = "http://localhost:11434/v1/",
        ApiKey = "secret",
        ChatModel = "gemma4:e4b",
        EmbeddingModel = "bge-m3",
        Temperature = 0.2,
        MaxTokens = 500,
        ReasoningEffort = "none"
    };

    private static (OpenAiCompatibleClient Client, FakeHttpHandler Handler) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond, AiOptions? options = null)
    {
        var handler = new FakeHttpHandler(respond);
        return (new OpenAiCompatibleClient(new HttpClient(handler), options ?? Options), handler);
    }

    [Fact]
    public async Task Embeddings_are_requested_in_one_call_and_returned_in_order()
    {
        var (client, handler) = Create(_ => FakeHttpHandler.Json(
            """{"data":[{"index":1,"embedding":[0.3,0.4]},{"index":0,"embedding":[0.1,0.2]}]}"""));

        var vectors = await ((IEmbeddingClient)client).EmbedAsync(["uno", "dos"], default);

        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://localhost:11434/v1/embeddings", request.RequestUri!.ToString());
        Assert.Equal("Bearer secret", request.Headers.Authorization!.ToString());

        using var json = JsonDocument.Parse(body);
        Assert.Equal("bge-m3", json.RootElement.GetProperty("model").GetString());
        Assert.Equal(2, json.RootElement.GetProperty("input").GetArrayLength());

        Assert.Equal(new[] { 0.1f, 0.2f }, vectors[0]);
        Assert.Equal(new[] { 0.3f, 0.4f }, vectors[1]);
    }

    [Fact]
    public async Task Chat_sends_the_settings_and_reads_the_first_choice()
    {
        var (client, handler) = Create(_ => FakeHttpHandler.Json(
            """{"choices":[{"index":0,"message":{"role":"assistant","content":"Son 14 días [1]."}}]}"""));

        var answer = await ((IChatClient)client).CompleteAsync(
            [new ChatMessage(ChatRoles.System, "reglas"), new ChatMessage(ChatRoles.User, "pregunta")], default);

        Assert.Equal("Son 14 días [1].", answer);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal("http://localhost:11434/v1/chat/completions", request.RequestUri!.ToString());

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        Assert.Equal("gemma4:e4b", root.GetProperty("model").GetString());
        Assert.Equal(0.2, root.GetProperty("temperature").GetDouble());
        Assert.Equal(500, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal("none", root.GetProperty("reasoning_effort").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("system", root.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal("pregunta", root.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Reasoning_effort_is_left_out_when_empty()
    {
        var options = new AiOptions { ReasoningEffort = "" };
        var (client, handler) = Create(_ => FakeHttpHandler.Json("""{"choices":[{"message":{"content":"ok"}}]}"""), options);

        await ((IChatClient)client).CompleteAsync([new ChatMessage(ChatRoles.User, "hola")], default);

        Assert.DoesNotContain("reasoning_effort", handler.Requests[0].Body);
    }

    [Fact]
    public async Task A_missing_model_explains_how_to_install_it()
    {
        var (client, _) = Create(_ => FakeHttpHandler.Json(
            """{"error":{"message":"model \"gemma4:e4b\" not found, try pulling it first","type":"api_error"}}""",
            HttpStatusCode.NotFound));

        var error = await Assert.ThrowsAsync<AiProviderException>(() =>
            ((IChatClient)client).CompleteAsync([new ChatMessage(ChatRoles.User, "hola")], default));

        Assert.Contains("not found", error.Message);
        Assert.Contains("ollama pull gemma4:e4b", error.Message);
    }

    [Fact]
    public async Task An_unreachable_server_is_reported_as_unavailable()
    {
        var (client, _) = Create(_ => throw new HttpRequestException("Connection refused"));

        var error = await Assert.ThrowsAsync<AiUnavailableException>(() =>
            ((IEmbeddingClient)client).EmbedAsync(["hola"], default));

        Assert.Contains("http://localhost:11434/v1/", error.Message);
    }

    [Fact]
    public async Task Status_lists_the_models_that_are_not_installed()
    {
        var (client, _) = Create(_ => FakeHttpHandler.Json("""{"object":"list","data":[{"id":"bge-m3:latest"},{"id":"llama3.2:3b"}]}"""));

        var status = await client.GetStatusAsync(default);

        Assert.True(status.Reachable);
        Assert.Equal(new[] { "gemma4:e4b" }, status.MissingModels);
        Assert.Contains("ollama pull gemma4:e4b", status.Message);
    }

    [Fact]
    public async Task Status_reports_when_the_server_is_off()
    {
        var (client, _) = Create(_ => throw new HttpRequestException("Connection refused"));

        var status = await client.GetStatusAsync(default);

        Assert.False(status.Reachable);
        Assert.Contains("Ollama", status.Message);
    }

    [Theory]
    [InlineData("bge-m3:latest", "bge-m3", true)]
    [InlineData("bge-m3", "bge-m3", true)]
    [InlineData("gemma4:e4b", "gemma4:e4b", true)]
    [InlineData("gemma4:latest", "gemma4:e4b", false)]
    [InlineData("GEMMA4:E4B", "gemma4:e4b", true)]
    public void Matches_installed_model_names(string installed, string configured, bool expected)
    {
        Assert.Equal(expected, OpenAiCompatibleClient.SameModel(installed, configured));
    }
}

public sealed class PlainTextExtractorTests
{
    [Fact]
    public async Task Keeps_accents_with_or_without_byte_order_mark()
    {
        var extractor = new PlainTextExtractor();
        var withBom = new MemoryStream([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("Días de licencia")]);
        var withoutBom = new MemoryStream(Encoding.UTF8.GetBytes("Días de licencia"));

        Assert.Equal("Días de licencia", Assert.Single(await extractor.ExtractAsync(withBom, default)).Text);
        Assert.Equal("Días de licencia", Assert.Single(await extractor.ExtractAsync(withoutBom, default)).Text);
    }

    [Fact]
    public async Task Empty_files_have_no_pages()
    {
        Assert.Empty(await new PlainTextExtractor().ExtractAsync(new MemoryStream(Encoding.UTF8.GetBytes("  \n ")), default));
    }
}
