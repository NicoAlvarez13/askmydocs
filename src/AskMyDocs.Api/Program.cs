using AskMyDocs.Api.Endpoints;
using AskMyDocs.Api.ErrorHandling;
using AskMyDocs.Core.Ingestion;
using AskMyDocs.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAskMyDocs(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddHealthChecks();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info = new OpenApiInfo
    {
        Title = "AskMyDocs API",
        Version = "v1",
        Description = "Ask questions about your own documents. Answers come only from the uploaded files and cite the fragments used. Runs with a local model (Ollama) or any OpenAI-compatible provider."
    };
    return Task.CompletedTask;
}));

// Uploads up to the configured size (plus room for the multipart envelope).
var maxUpload = (builder.Configuration.GetSection("Ingestion").Get<IngestionOptions>() ?? new IngestionOptions()).MaxFileSizeBytes;
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = maxUpload + 1024 * 1024);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = maxUpload + 1024 * 1024);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "AskMyDocs API v1");
    options.DocumentTitle = "AskMyDocs API";
});

app.MapAskMyDocsEndpoints();
app.MapHealthChecks("/health");

if (app.Configuration.GetValue("Database:InitializeOnStartup", true))
    await DatabaseInitializer.InitializeAsync(app.Services);

await app.RunAsync();

/// <summary>Exposed so the integration tests can start the API with WebApplicationFactory.</summary>
public partial class Program { }
