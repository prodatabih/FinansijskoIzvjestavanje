using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/tenants")]
public sealed class TenantsController(TenantService tenants) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(Permissions.TenantsAssignedRead, Permissions.TenantsAllRead)]
    public async Task<ActionResult<IReadOnlyList<TenantDto>>> List(
        [FromQuery] string? search = null,
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default)
    {
        return Ok(await tenants.ListAsync(search, includeInactive, ct));
    }

    [HttpGet("{id:guid}")]
    [HasAnyPermission(Permissions.TenantsAssignedRead, Permissions.TenantsAllRead)]
    public async Task<ActionResult<TenantDto>> Get(Guid id, CancellationToken ct)
    {
        return Ok(await tenants.GetByIdAsync(id, ct));
    }

    [HttpPost]
    [HasAnyPermission(Permissions.TenantsAllWrite, Permissions.TenantsAssignedWrite)]
    public async Task<ActionResult<TenantDto>> Create([FromBody] CreateTenantRequest request, CancellationToken ct)
    {
        var created = await tenants.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [HasAnyPermission(Permissions.TenantsAllWrite, Permissions.TenantsAssignedWrite)]
    public async Task<ActionResult<TenantDto>> Update(Guid id, [FromBody] UpdateTenantRequest request, CancellationToken ct)
    {
        return Ok(await tenants.UpdateAsync(id, request, ct));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.TenantsAllWrite)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await tenants.DeleteAsync(id, ct);
        return NoContent();
    }
}
