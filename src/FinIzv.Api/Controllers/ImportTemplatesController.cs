using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/import-templates")]
public sealed class ImportTemplatesController(ImportTemplateService templates) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<ImportTemplateDto>>> List(
        [FromQuery] Guid? tenantId = null,
        CancellationToken ct = default)
    {
        return Ok(await templates.ListAsync(tenantId, ct));
    }

    [HttpPost]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    public async Task<ActionResult<ImportTemplateDto>> Create(
        [FromBody] CreateImportTemplateRequest request,
        CancellationToken ct = default)
    {
        var created = await templates.CreateAsync(request, ct);
        return Created(string.Empty, created);
    }

    [HttpDelete("{id:guid}")]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct = default)
    {
        await templates.DeleteAsync(id, ct);
        return NoContent();
    }
}
