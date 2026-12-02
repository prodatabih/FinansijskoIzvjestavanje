using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/audit")]
public sealed class AuditController(AuditQueryService auditQuery) : ControllerBase
{
    [HttpGet]
    [HasPermission(Permissions.AuditAllRead)]
    public async Task<ActionResult<IReadOnlyList<AuditLogDto>>> List(
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? entityType = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default)
    {
        return Ok(await auditQuery.ListAsync(from, to, entityType, limit, ct));
    }
}
