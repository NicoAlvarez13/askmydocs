using AskMyDocs.Core.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AskMyDocs.Api.ErrorHandling;

/// <summary>
/// Turns exceptions into problem details with a message the web page can show as is:
/// 400 invalid input, 404 not found, 502 the AI server returned an error, 503 the AI server is unreachable.
/// </summary>
public sealed class ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            ValidationException e => (StatusCodes.Status400BadRequest, "Solicitud inválida.", e.Message),
            BadHttpRequestException e => (StatusCodes.Status400BadRequest, "Solicitud inválida.", e.Message),
            NotFoundException e => (StatusCodes.Status404NotFound, "No encontrado.", e.Message),
            AiProviderException e => (StatusCodes.Status502BadGateway, "Error del servidor de IA.", e.Message),
            AiUnavailableException e => (StatusCodes.Status503ServiceUnavailable, "Servidor de IA no disponible.", e.Message),
            _ => (StatusCodes.Status500InternalServerError, "Error inesperado.", "Ocurrió un error inesperado. Revisá los logs del servidor.")
        };

        if (status >= 500)
            logger.LogError(exception, "Error while processing {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = detail },
            Exception = exception
        });
    }
}
