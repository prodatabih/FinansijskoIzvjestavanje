using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpAuditTools(
    McpToolRunner runner,
    AuditQueryService auditQuery,
    McpTokenService tokenService)
{
    [McpMirrors(typeof(AuditController), nameof(AuditController.List))]
    [HasPermission(Permissions.AuditAllRead)]
    [McpServerTool(Name = "revizijski_log", ReadOnly = true, Title = "Revizijski log")]
    [Description("Vraća zapise revizijskog traga (AuditLogs) za odabrani period (ISO datumi od–do) i tip entiteta.")]
    public Task<string> RevizijskiLog(
        [Description("Početni datum/vrijeme (ISO 8601).")] DateTimeOffset? od = null,
        [Description("Završni datum/vrijeme (ISO 8601).")] DateTimeOffset? @do = null,
        [Description("Filter po tipu entiteta (npr. Tenant, McpToken).")] string? entitet = null,
        [Description("Maksimalan broj redova (1–500).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("revizijski_log", new { od, @do, entitet, limit },
            () => auditQuery.ListAsync(od, @do, entitet, limit, ct), ct);

    [McpMirrors(typeof(McpController), nameof(McpController.ListCalls))]
    [HasPermission(Permissions.AuditAllRead)]
    [McpServerTool(Name = "pozivi_iz_chata", ReadOnly = true, Title = "Log poziva iz chata")]
    [Description("Vraća log poziva MCP alata (vrijeme, korisnik, token, alat, trajanje u ms, broj redova i ishod).")]
    public Task<string> PoziviIzChata(
        [Description("Početni datum/vrijeme (ISO 8601).")] DateTimeOffset? od = null,
        [Description("Završni datum/vrijeme (ISO 8601).")] DateTimeOffset? @do = null,
        [Description("Filter po nazivu MCP alata.")] string? alat = null,
        [Description("Maksimalan broj redova (1–500).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("pozivi_iz_chata", new { od, @do, alat, limit },
            () => tokenService.ListCallsAsync(od, @do, alat, limit, ct), ct);
}
