using FinIzv.Api.Mcp;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

public sealed record CreateMcpTokenRequest(string Name);

[ApiController]
[Route("api/v1/mcp")]
public sealed class McpController(
    McpTokenService tokenService,
    McpToolCatalogService toolCatalog) : ControllerBase
{
    [HttpGet("tokens")]
    [HasPermission(Permissions.McpUse)]
    [NoMcp("Upravljanje ličnim MCP tokenima dostupno je isključivo kroz aplikaciju.")]
    public async Task<ActionResult<IReadOnlyList<McpTokenListItemDto>>> ListMyTokens(CancellationToken ct)
    {
        return Ok(await tokenService.ListMyTokensAsync(ct));
    }

    [HttpPost("tokens")]
    [HasPermission(Permissions.McpUse)]
    [NoMcp("Kreiranje MCP tokena dostupno je samo kroz aplikaciju — chat sam sebi ne otvara vrata.")]
    public async Task<ActionResult<CreatedMcpTokenDto>> CreateToken([FromBody] CreateMcpTokenRequest request, CancellationToken ct)
    {
        var created = await tokenService.CreateTokenAsync(request.Name, ct);
        return Created(string.Empty, created);
    }

    [HttpDelete("tokens/{id:guid}")]
    [HasAnyPermission(Permissions.McpUse, Permissions.McpTokensAllManage)]
    [NoMcp("Opoziv MCP tokena radi sigurnosti izvršava se isključivo kroz aplikaciju.")]
    public async Task<IActionResult> RevokeToken(Guid id, CancellationToken ct)
    {
        await tokenService.RevokeTokenAsync(id, ct);
        return NoContent();
    }

    [HttpGet("tools")]
    [HasPermission(Permissions.McpUse)]
    [NoMcp("Popis dostupnih alata u chatu već je dostupan kroz standardni MCP tools/list poziv.")]
    public async Task<ActionResult<IReadOnlyList<AvailableMcpToolDto>>> ListAvailableTools()
    {
        var tools = await toolCatalog.GetAvailableForUserAsync(User);
        return Ok(tools);
    }

    [HttpGet("calls")]
    [HasPermission(Permissions.AuditAllRead)]
    public async Task<ActionResult<IReadOnlyList<McpCallLogDto>>> ListCalls(
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? toolName = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default)
    {
        return Ok(await tokenService.ListCallsAsync(from, to, toolName, limit, ct));
    }
}
