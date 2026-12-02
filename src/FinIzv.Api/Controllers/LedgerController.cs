using FinIzv.Api.Mcp;
using FinIzv.Application.Services;
using FinIzv.Domain.Common;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/ledger")]
public sealed class LedgerController(LedgerService ledger) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<LedgerEntryDto>>> Query(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid? fiscalPeriodId = null,
        [FromQuery] string? accountCode = null,
        [FromQuery] DateOnly? dateFrom = null,
        [FromQuery] DateOnly? dateTo = null,
        [FromQuery] string? partner = null,
        [FromQuery] int limit = 500,
        CancellationToken ct = default)
    {
        return Ok(await ledger.QueryEntriesAsync(tenantId, fiscalPeriodId, accountCode, dateFrom, dateTo, partner, limit, ct));
    }

    [HttpGet("aging")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<AgingSummaryDto>> Aging(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string side = "Receivables",
        [FromQuery] DateOnly? asOfDate = null,
        CancellationToken ct = default)
    {
        return Ok(await ledger.ComputeAgingAsync(tenantId, fiscalPeriodId, side, asOfDate, ct));
    }

    [HttpGet("top-partners")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<TopPartnerDto>>> TopPartners(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string side = "Customers",
        [FromQuery] int top = 10,
        CancellationToken ct = default)
    {
        return Ok(await ledger.GetTopPartnersAsync(tenantId, fiscalPeriodId, side, top, ct));
    }

    [HttpPost("rows")]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    public async Task<ActionResult<LedgerImportSummaryDto>> ImportRows(
        [FromBody] ImportLedgerRowsRequest request,
        CancellationToken ct = default)
    {
        var summary = await ledger.ImportRowsAsync(request, ct);
        return Created(string.Empty, summary);
    }

    [HttpPost("upload")]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV fajlova kartica vrši se kroz aplikaciju; za strukturirani unos postoji alat uvezi_karticu_konta.")]
    [RequestSizeLimit(30 * 1024 * 1024)]
    public async Task<ActionResult<LedgerImportSummaryDto>> UploadFile(
        [FromForm] Guid tenantId,
        [FromForm] Guid fiscalPeriodId,
        [FromForm] IFormFile file,
        [FromForm] bool replaceExisting = true,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX ili CSV fajl kartice konta.");

        await using var stream = file.OpenReadStream();
        var summary = await ledger.ImportFromFileAsync(tenantId, fiscalPeriodId, stream, file.FileName, replaceExisting, ct);
        return Created(string.Empty, summary);
    }
}
