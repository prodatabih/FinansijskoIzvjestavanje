using FinIzv.Api.Mcp;
using FinIzv.Application.Engine;
using FinIzv.Application.Services;
using FinIzv.Domain.Common;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/budgets")]
public sealed class BudgetsController(BudgetAndForecastService budgets) : ControllerBase
{
    public sealed record UploadBudgetBase64Request(
        string FileName,
        string FileContentBase64,
        bool ReplaceAll = true);

    [HttpGet]
    [HasPermission(Permissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<BudgetVersionSummaryDto>>> ListBudgets(
        [FromQuery] Guid tenantId,
        [FromQuery] int? fiscalYear = null,
        CancellationToken ct = default) =>
        Ok(await budgets.ListBudgetsAsync(tenantId, fiscalYear, ct));

    [HttpGet("{budgetVersionId:guid}")]
    [HasPermission(Permissions.ControllingAssignedRead)]
    public async Task<ActionResult<BudgetVersionDetailDto>> GetBudget(
        Guid budgetVersionId,
        CancellationToken ct = default) =>
        Ok(await budgets.GetBudgetAsync(budgetVersionId, ct));

    [HttpPost]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    public async Task<ActionResult<BudgetVersionDetailDto>> CreateBudget(
        [FromBody] CreateBudgetRequest request,
        CancellationToken ct = default)
    {
        var created = await budgets.CreateBudgetAsync(request, ct);
        return CreatedAtAction(nameof(GetBudget), new { budgetVersionId = created.Id }, created);
    }

    [HttpPut("{budgetVersionId:guid}/lines")]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    public async Task<ActionResult<BudgetVersionDetailDto>> UpsertBudgetLines(
        Guid budgetVersionId,
        [FromBody] UpsertBudgetLinesRequest request,
        CancellationToken ct = default) =>
        Ok(await budgets.UpsertBudgetLinesAsync(request with { BudgetVersionId = budgetVersionId }, ct));

    [HttpPost("{budgetVersionId:guid}/upload-base64")]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV fajlova budžeta vrši se kroz aplikaciju; za strukturirani unos postoji alat azuriraj_stavke_budzeta.")]
    [RequestSizeLimit(15 * 1024 * 1024)]
    public async Task<ActionResult<BudgetVersionDetailDto>> UploadBudgetBase64(
        Guid budgetVersionId,
        [FromBody] UploadBudgetBase64Request request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.FileContentBase64) || string.IsNullOrWhiteSpace(request.FileName))
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX ili CSV fajl budžeta.");

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(request.FileContentBase64);
        }
        catch (FormatException)
        {
            throw DomainException.Validation("INVALID_UPLOAD", "Sadržaj fajla nije ispravno kodiran.");
        }

        await using var stream = new MemoryStream(bytes, writable: false);
        return Ok(await budgets.ImportBudgetFromFileAsync(budgetVersionId, stream, request.FileName, request.ReplaceAll, ct));
    }

    [HttpPost("{budgetVersionId:guid}/approve")]
    [HasPermission(Permissions.BudgetsAssignedApprove)]
    public async Task<ActionResult<BudgetVersionDetailDto>> ApproveBudget(
        Guid budgetVersionId,
        CancellationToken ct = default) =>
        Ok(await budgets.ApproveBudgetAsync(budgetVersionId, ct));

    [HttpDelete("{budgetVersionId:guid}")]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    public async Task<IActionResult> DeleteBudget(Guid budgetVersionId, CancellationToken ct = default)
    {
        await budgets.DeleteBudgetAsync(budgetVersionId, ct);
        return NoContent();
    }

    [HttpGet("variance")]
    [HasPermission(Permissions.ControllingAssignedRead)]
    public async Task<ActionResult<VarianceAnalysisDto>> GetVariance(
        [FromQuery] Guid tenantId,
        [FromQuery] int fiscalYear,
        [FromQuery] Guid? budgetVersionId = null,
        [FromQuery] string scope = "YTD",
        [FromQuery] int? month = null,
        CancellationToken ct = default) =>
        Ok(await budgets.GetVarianceAnalysisAsync(tenantId, fiscalYear, budgetVersionId, scope, month, ct));

    [HttpGet("reforecast")]
    [HasPermission(Permissions.ControllingAssignedRead)]
    public async Task<ActionResult<RollingForecastDto>> GetRollingForecast(
        [FromQuery] Guid tenantId,
        [FromQuery] int fiscalYear,
        [FromQuery] int? actualThroughMonth = null,
        [FromQuery] Guid? budgetVersionId = null,
        CancellationToken ct = default) =>
        Ok(await budgets.GetRollingForecastAsync(tenantId, fiscalYear, actualThroughMonth, budgetVersionId, ct));

    [HttpGet("what-if/simulate")]
    [HasPermission(Permissions.ControllingAssignedRead)]
    public async Task<ActionResult<WhatIfSimulationResultDto>> SimulateWhatIf(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] decimal revenueDeltaPct = 0m,
        [FromQuery] decimal cogsDeltaPct = 0m,
        [FromQuery] decimal payrollDeltaPct = 0m,
        [FromQuery] decimal otherOpexDeltaPct = 0m,
        [FromQuery] decimal dsoDeltaDays = 0m,
        [FromQuery] decimal dpoDeltaDays = 0m,
        [FromQuery] decimal dioDeltaDays = 0m,
        [FromQuery] decimal taxRatePct = 10m,
        CancellationToken ct = default)
    {
        var p = new WhatIfParametersDto(revenueDeltaPct, cogsDeltaPct, payrollDeltaPct, otherOpexDeltaPct, dsoDeltaDays, dpoDeltaDays, dioDeltaDays, taxRatePct);
        return Ok(await budgets.SimulateWhatIfAsync(tenantId, fiscalPeriodId, p, ct));
    }

    [HttpGet("what-if/scenarios")]
    [HasPermission(Permissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<WhatIfScenarioDto>>> ListScenarios(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid? fiscalPeriodId = null,
        CancellationToken ct = default) =>
        Ok(await budgets.ListScenariosAsync(tenantId, fiscalPeriodId, ct));

    [HttpPost("what-if/scenarios")]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    public async Task<ActionResult<WhatIfScenarioDto>> SaveScenario(
        [FromBody] SaveWhatIfScenarioRequest request,
        CancellationToken ct = default) =>
        Created(string.Empty, await budgets.SaveScenarioAsync(request, ct));

    [HttpDelete("what-if/scenarios/{scenarioId:guid}")]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    public async Task<IActionResult> DeleteScenario(Guid scenarioId, CancellationToken ct = default)
    {
        await budgets.DeleteScenarioAsync(scenarioId, ct);
        return NoContent();
    }
}
