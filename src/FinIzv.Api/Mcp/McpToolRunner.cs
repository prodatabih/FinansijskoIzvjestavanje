using System.Diagnostics;
using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using FinIzv.Infrastructure.Persistence;

namespace FinIzv.Api.Mcp;

/// <summary>
/// Centralni izvršilac za sve MCP alate: poziva servis, prevodi greške, formatira izlaz i upisuje log poziva.
/// Nema vlastitu listu prava — prava štiti AddAuthorizationFilters(), a opseg servis.
/// </summary>
public sealed class McpToolRunner(
    ICurrentUser currentUser,
    IServiceScopeFactory scopeFactory,
    ILogger<McpToolRunner> logger)
{
    public async Task<string> RunAsync<T>(
        string toolName,
        object? arguments,
        Func<Task<T>> action,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var outcome = "ok";
        var rowCount = 0;

        try
        {
            var result = await action();
            var (payload, rows) = McpOutput.FormatResult(result);
            rowCount = rows;
            return payload;
        }
        catch (DomainException ex)
        {
            outcome = $"domain:{ex.Code}";
            return JsonSerializer.Serialize(new
            {
                greska = ex.Message,
                kod = ex.Code
            }, McpOutput.Json);
        }
        catch (Exception ex)
        {
            outcome = "error";
            var corrId = currentUser.CorrelationId;
            logger.LogError(ex, "Greška u MCP alatu {ToolName} ({CorrelationId})", toolName, corrId);
            return JsonSerializer.Serialize(new
            {
                greska = $"Greška na serveru. Oznaka: {corrId}"
            }, McpOutput.Json);
        }
        finally
        {
            sw.Stop();
            await TryWriteCallLogAsync(toolName, arguments, (int)sw.ElapsedMilliseconds, rowCount, outcome);
        }
    }

    private async Task TryWriteCallLogAsync(
        string toolName,
        object? arguments,
        int durationMs,
        int rowCount,
        string outcome)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var argsJson = arguments is null
                ? "{}"
                : JsonSerializer.Serialize(arguments, McpOutput.Json);

            if (argsJson.Length > 4000)
                argsJson = argsJson[..4000];

            db.McpCallLogs.Add(new McpCallLog
            {
                CalledAt = DateTimeOffset.UtcNow,
                UserId = currentUser.UserId ?? Guid.Empty,
                UserEmail = currentUser.Email ?? "nepoznat",
                McpTokenId = currentUser.McpTokenId,
                TokenName = currentUser.McpTokenName,
                ToolName = toolName,
                ArgumentsJson = argsJson,
                DurationMs = durationMs,
                RowCount = rowCount,
                Outcome = outcome,
                CorrelationId = currentUser.CorrelationId
            });

            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // Upis u log nikada ne smije oboriti odgovor alata
            logger.LogWarning(ex, "Nije uspio upis u McpCalls za alat {ToolName}", toolName);
        }
    }
}
