using FinIzv.Api.Mcp;
using FinIzv.Application.Services;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/trial-balance")]
public sealed class TrialBalanceController(TrialBalanceService trialBalance) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    public async Task<ActionResult<ActiveTrialBalanceDto>> GetActive(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string? accountPrefix = null,
        [FromQuery] bool includeZeroBalances = true,
        CancellationToken ct = default)
    {
        return Ok(await trialBalance.GetActiveAsync(tenantId, fiscalPeriodId, accountPrefix, includeZeroBalances, ct));
    }

    [HttpGet("imports")]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<TrialBalanceImportSummaryDto>>> ListImports(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        return Ok(await trialBalance.ListImportsAsync(tenantId, fiscalPeriodId, ct));
    }

    [HttpPost("rows")]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    public async Task<ActionResult<TrialBalanceImportSummaryDto>> ImportRows(
        [FromBody] ImportTrialBalanceRowsRequest request,
        CancellationToken ct = default)
    {
        var summary = await trialBalance.ImportRowsAsync(request, ct);
        return Created(string.Empty, summary);
    }

    [HttpPost("upload")]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV/XML fajlova vrši se kroz aplikaciju; strukturirani unos dostupan je kroz alat uvezi_bruto_bilans.")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<ActionResult<TrialBalanceImportSummaryDto>> UploadFile(
        [FromForm] Guid tenantId,
        [FromForm] Guid fiscalPeriodId,
        [FromForm] IFormFile file,
        [FromForm] Guid? templateId = null,
        [FromForm] TrialBalanceImportMode importMode = TrialBalanceImportMode.Cumulative,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX, CSV ili XML fajl bruto bilansa.");

        await using var stream = file.OpenReadStream();
        var summary = await trialBalance.ImportFromFileAsync(
            tenantId, fiscalPeriodId, stream, file.FileName, templateId, importMode, ct);
        return Created(string.Empty, summary);
    }
}
