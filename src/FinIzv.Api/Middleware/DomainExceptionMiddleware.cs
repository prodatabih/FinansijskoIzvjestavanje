using System.Text.Json;
using FinIzv.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Middleware;

/// <summary>
/// Pretvara DomainException i neočekivane greške u RFC 7807 ProblemDetails sa code i correlationId.
/// Stack trace nikada ne izlazi iz procesa.
/// </summary>
public sealed class DomainExceptionMiddleware(
    RequestDelegate next,
    ILogger<DomainExceptionMiddleware> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            if (context.Response.HasStarted) throw;
            await WriteProblemAsync(context, ex.StatusCode, ex.Code, TitleForStatus(ex.StatusCode), ex.Message);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Klijent je zatvorio konekciju (npr. SSE/MCP stream) — nije serverska greška
        }
        catch (Exception ex)
        {
            var correlationId = context.Items["CorrelationId"] as string ?? context.TraceIdentifier;
            logger.LogError(ex, "Neočekivana greška na zahtjevu {CorrelationId}: {Method} {Path}",
                correlationId, context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted) throw;
            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "INTERNAL_SERVER_ERROR",
                "Greška na serveru",
                "Došlo je do neočekivane greške. Pokušajte ponovo ili javite oznaku zahtjeva podršci.");
        }
    }

    private static async Task WriteProblemAsync(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail)
    {
        var correlationId = context.Items["CorrelationId"] as string ?? context.TraceIdentifier;

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["code"] = code;
        problem.Extensions["correlationId"] = correlationId;

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, JsonOptions));
    }

    private static string TitleForStatus(int status) => status switch
    {
        400 => "Neispravan zahtjev",
        401 => "Potrebna prijava",
        403 => "Pristup odbijen",
        404 => "Nije pronađeno",
        409 => "Sukob podataka",
        412 => "Preduvjet nije ispunjen",
        _ => "Greška"
    };
}
