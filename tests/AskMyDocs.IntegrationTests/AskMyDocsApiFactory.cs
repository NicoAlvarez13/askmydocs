using AskMyDocs.Core.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace AskMyDocs.IntegrationTests;

/// <summary>
/// Runs the real API against a real PostgreSQL with pgvector (in Docker, via Testcontainers).
/// The AI models are replaced by deterministic fakes, so the tests do not need Ollama and always give the same results.
/// Set ASKMYDOCS_TEST_CONNECTION to use an existing database instead of a container.
/// </summary>
public sealed class AskMyDocsApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public TestChatClient Chat { get; } = new();

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("ASKMYDOCS_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            _container = new PostgreSqlBuilder().WithImage("pgvector/pgvector:pg16").Build();
            await _container.StartAsync();
            connectionString = _container.GetConnectionString();
        }

        Environment.SetEnvironmentVariable("ConnectionStrings__Default", connectionString);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmbeddingClient>();
            services.RemoveAll<IChatClient>();
            services.AddSingleton<IEmbeddingClient, TestEmbeddingClient>();
            services.AddSingleton<IChatClient>(Chat);
        });
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<AskMyDocsApiFactory>
{
    public const string Name = "AskMyDocs API";
}

/// <summary>Word-hashing embeddings: texts that share words end up close together.</summary>
public sealed class TestEmbeddingClient : IEmbeddingClient
{
    public string ModelName => "test-embeddings";

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<float[]>>(inputs.Select(Embed).ToList());

    private static float[] Embed(string text)
    {
        var vector = new float[64];
        foreach (var word in text.ToLowerInvariant().Split([' ', '.', ',', '?', '¿', ':', ';', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var hash = 17;
            foreach (var c in word) hash = unchecked(hash * 31 + c);
            vector[Math.Abs(hash % 64)] += 1;
        }
        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        return norm == 0 ? vector : vector.Select(v => v / norm).ToArray();
    }
}

/// <summary>Always answers citing the first fragment, and remembers what it received.</summary>
public sealed class TestChatClient : IChatClient
{
    public string ModelName => "test-chat";
    public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

    public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        lock (Calls) Calls.Add(messages);
        return Task.FromResult("Según el documento, son catorce días [1].");
    }
}
