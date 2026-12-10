using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using OrderTracking.Application.Exceptions;

namespace OrderTracking.Api.ErrorHandling;

/// <summary>
/// Tratamento centralizado de exceções: loga com contexto e devolve ProblemDetails (RFC 7807)
/// com o traceId, sem vazar detalhes internos para o cliente.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            MessagingUnavailableException e =>
                (StatusCodes.Status503ServiceUnavailable, "Mensageria indisponível", e.Message),
            BadHttpRequestException e =>
                (StatusCodes.Status400BadRequest, "Requisição inválida", e.Message),
            OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested =>
                (StatusCodes.Status499ClientClosedRequest, "Requisição cancelada", (string?)null),
            _ =>
                (StatusCodes.Status500InternalServerError, "Erro interno", "Ocorreu um erro inesperado. Use o traceId para rastrear o problema.")
        };

        if (status >= 500)
            logger.LogError(exception, "Erro não tratado em {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        else
            logger.LogWarning(exception, "Requisição {Method} {Path} falhou com {Status}", httpContext.Request.Method, httpContext.Request.Path, status);

        if (status == StatusCodes.Status503ServiceUnavailable)
            httpContext.Response.Headers.RetryAfter = "5";

        httpContext.Response.StatusCode = status;

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };
        problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        });
    }
}
