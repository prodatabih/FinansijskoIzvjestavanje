using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/periods")]
public sealed class FiscalPeriodsController(FiscalPeriodService periods) : ControllerBase
{
    [HttpGet]
    [HasPermission(Permissions.PeriodsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<FiscalPeriodDto>>> List(
        [FromQuery] Guid tenantId,
        [FromQuery] int? year = null,
        CancellationToken ct = default)
    {
        return Ok(await periods.ListAsync(tenantId, year, ct));
    }

    [HttpPost]
    [HasPermission(Permissions.PeriodsAssignedLock)]
    public async Task<ActionResult<FiscalPeriodDto>> Create(
        [FromBody] CreateFiscalPeriodRequest request,
        CancellationToken ct = default)
    {
        var created = await periods.CreateAsync(request, ct);
        return Created(string.Empty, created);
    }

    [HttpPost("bulk")]
    [HasPermission(Permissions.PeriodsAssignedLock)]
    public async Task<ActionResult<BulkCreatePeriodsResultDto>> CreateBulk(
        [FromBody] CreateBulkFiscalPeriodsRequest request,
        CancellationToken ct = default)
    {
        var result = await periods.CreateBulkAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/lock")]
    [HasPermission(Permissions.PeriodsAssignedLock)]
    public async Task<ActionResult<FiscalPeriodDto>> Lock(Guid id, CancellationToken ct = default)
    {
        return Ok(await periods.LockAsync(id, ct));
    }

    [HttpPost("{id:guid}/unlock")]
    [HasPermission(Permissions.PeriodsAllUnlock)]
    public async Task<ActionResult<FiscalPeriodDto>> Unlock(
        Guid id,
        [FromBody] UnlockFiscalPeriodRequest request,
        CancellationToken ct = default)
    {
        return Ok(await periods.UnlockAsync(id, request.Reason, ct));
    }
}
