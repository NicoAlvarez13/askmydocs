using AskMyDocs.Core.Ai;
using AskMyDocs.Core.Answers;
using AskMyDocs.Core.Documents;
using AskMyDocs.Core.Ingestion;
using AskMyDocs.Infrastructure.Ai;
using AskMyDocs.Infrastructure.Extraction;
using AskMyDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AskMyDocs.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddAskMyDocs(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("The connection string 'Default' is not configured.");

        var ai = configuration.GetSection(AiOptions.SectionName).Get<AiOptions>() ?? new AiOptions();
        var ingestion = configuration.GetSection("Ingestion").Get<IngestionOptions>() ?? new IngestionOptions();
        var ask = configuration.GetSection("Ask").Get<AskOptions>() ?? new AskOptions();

        services.AddSingleton(ai);
        services.AddSingleton(ingestion);
        services.AddSingleton(ask);
        services.AddSingleton(TimeProvider.System);

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.UseVector()));
        services.AddScoped<IDocumentStore, PostgresDocumentStore>();

        services.AddHttpClient<OpenAiCompatibleClient>();
        services.AddTransient<IChatClient>(sp => sp.GetRequiredService<OpenAiCompatibleClient>());
        services.AddTransient<IEmbeddingClient>(sp => sp.GetRequiredService<OpenAiCompatibleClient>());

        services.AddSingleton<IDocumentTextExtractor, PdfTextExtractor>();
        services.AddSingleton<IDocumentTextExtractor, PlainTextExtractor>();

        services.AddScoped<IngestionService>();
        services.AddScoped<AskService>();

        return services;
    }
}

public static class DatabaseInitializer
{
    /// <summary>Creates the database, the pgvector extension and the tables if they do not exist.</summary>
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync(cancellationToken);
    }
}
