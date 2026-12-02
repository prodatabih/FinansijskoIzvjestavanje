using FinIzv.Api.Mcp;
using FinIzv.Application.Engine;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/management")]
public sealed class ManagementController(ManagementReportingService management) : ControllerBase
{
    [HttpGet("monthly-overview")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<MonthlyOverviewDto>> GetMonthlyOverview(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        return Ok(await management.GetMonthlyOverviewAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct));
    }

    [HttpGet("kpis")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<KpiSummaryDto>> GetKpis(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        return Ok(await management.GetKpisAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct));
    }

    [HttpGet("anomalies")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<AccountingAnomalyDto>>> DetectAnomalies(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        [FromQuery] decimal thresholdPct = 30m,
        CancellationToken ct = default)
    {
        return Ok(await management.DetectAnomaliesAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, thresholdPct, ct));
    }

    [HttpGet("cash-flow")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<CashFlowResultDto>> GetCashFlow(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string method = "indirect",
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        return Ok(await management.GetCashFlowAsync(tenantId, fiscalPeriodId, method, compareFiscalPeriodId, ct));
    }

    [HttpGet("equity-changes")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<EquityChangesResultDto>> GetEquityChanges(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        return Ok(await management.GetEquityChangesAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct));
    }

    [HttpGet("notes")]
    [HasPermission(Permissions.ReportsAssignedRead)]
    public async Task<ActionResult<FinancialNotesDto?>> GetNotes(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        return Ok(await management.GetLatestNotesAsync(tenantId, fiscalPeriodId, ct));
    }

    [HttpPost("notes/generate")]
    [HasPermission(Permissions.ReportsAssignedGenerate)]
    public async Task<ActionResult<FinancialNotesDto>> GenerateNotes(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var draft = await management.GenerateNotesDraftAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        return Created(string.Empty, draft);
    }

    [HttpPut("notes/{notesId:guid}")]
    [HasPermission(Permissions.ReportsAssignedGenerate)]
    public async Task<ActionResult<FinancialNotesDto>> UpdateNotes(
        Guid notesId,
        [FromBody] SaveNotesRequest request,
        CancellationToken ct = default)
    {
        return Ok(await management.UpdateNotesAsync(notesId, request, ct));
    }

    [HttpGet("monthly-overview/export/pdf")]
    [HasPermission(Permissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje binarnog PDF fajla VIP pregleda vrši se kroz aplikaciju; podaci su dostupni kroz alat mjesecni_pregled.")]
    public async Task<IActionResult> ExportMonthlyPdf(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var (bytes, name, contentType) = await management.ExportMonthlyOverviewAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, "pdf", ct);
        return File(bytes, contentType, name);
    }

    [HttpGet("monthly-overview/export/xlsx")]
    [HasPermission(Permissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje binarnog XLSX fajla VIP pregleda vrši se kroz aplikaciju; podaci su dostupni kroz alat mjesecni_pregled.")]
    public async Task<IActionResult> ExportMonthlyXlsx(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var (bytes, name, contentType) = await management.ExportMonthlyOverviewAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, "xlsx", ct);
        return File(bytes, contentType, name);
    }
}
