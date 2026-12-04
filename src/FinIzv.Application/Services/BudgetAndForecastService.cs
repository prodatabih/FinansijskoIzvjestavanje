using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record BudgetLineDto(
    Guid Id,
    string TargetType,
    string TargetCode,
    string TargetLabel,
    string? DimensionCode,
    decimal M01, decimal M02, decimal M03, decimal M04,
    decimal M05, decimal M06, decimal M07, decimal M08,
    decimal M09, decimal M10, decimal M11, decimal M12,
    decimal AnnualTotal);

public sealed record BudgetVersionSummaryDto(
    Guid Id,
    Guid TenantId,
    int FiscalYear,
    string Name,
    string VersionType,
    string Status,
    bool IsActive,
    int LineCount,
    decimal TotalPlannedRevenue,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ApprovedAt);

public sealed record BudgetVersionDetailDto(
    Guid Id,
    Guid TenantId,
    int FiscalYear,
    string Name,
    string VersionType,
    string Status,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ApprovedAt,
    IReadOnlyList<BudgetLineDto> Lines);

public sealed record CreateBudgetRequest(
    Guid TenantId,
    int FiscalYear,
    string Name,
    BudgetVersionType VersionType = BudgetVersionType.Budget);

public sealed record BudgetLineInputDto(
    BudgetTargetType TargetType,
    string TargetCode,
    string TargetLabel,
    string? DimensionCode = null,
    decimal? AnnualAmount = null,
    bool UsePriorYearSeasonality = false,
    decimal M01 = 0m, decimal M02 = 0m, decimal M03 = 0m, decimal M04 = 0m,
    decimal M05 = 0m, decimal M06 = 0m, decimal M07 = 0m, decimal M08 = 0m,
    decimal M09 = 0m, decimal M10 = 0m, decimal M11 = 0m, decimal M12 = 0m);

public sealed record UpsertBudgetLinesRequest(
    Guid BudgetVersionId,
    bool ReplaceAll,
    IReadOnlyList<BudgetLineInputDto> Lines);

public sealed record WhatIfScenarioDto(
    Guid Id,
    Guid TenantId,
    Guid FiscalPeriodId,
    string Name,
    string? Description,
    WhatIfParametersDto Parameters,
    WhatIfSimulationResultDto Result,
    DateTimeOffset CreatedAt);

public sealed record SaveWhatIfScenarioRequest(
    Guid TenantId,
    Guid FiscalPeriodId,
    string Name,
    string? Description,
    WhatIfParametersDto Parameters);

/// <summary>
/// Servis za Budžetiranje (Plan vs. Ostvarenje), Rolling Forecast (YTD + Plan) i Šta-ako (What-If) simulacije.
/// </summary>
public sealed class BudgetAndForecastService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    ControllingService controllingService,
    AccountingEngineService accountingEngine,
    IBudgetFileParser budgetParser,
    IAuditService audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<IReadOnlyList<BudgetVersionSummaryDto>> ListBudgetsAsync(
        Guid tenantId,
        int? fiscalYear = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        var q = db.BudgetVersions.AsNoTracking()
            .Include(b => b.Lines)
            .Where(b => b.TenantId == tenantId);

        if (allowedYear.HasValue) q = q.Where(b => b.FiscalYear == allowedYear.Value);
        if (fiscalYear.HasValue) q = q.Where(b => b.FiscalYear == fiscalYear.Value);

        var list = await q
            .OrderByDescending(b => b.FiscalYear)
            .ThenByDescending(b => b.IsActive)
            .ThenByDescending(b => b.CreatedAt)
            .ToListAsync(ct);

        return list.Select(b => new BudgetVersionSummaryDto(
            b.Id, b.TenantId, b.FiscalYear, b.Name, b.VersionType.ToString(), b.Status.ToString(), b.IsActive,
            b.Lines.Count,
            Math.Round(b.Lines.Where(l =>
                string.Equals(l.TargetCode, ManagementPnlEngine.CatRevenue, StringComparison.OrdinalIgnoreCase) ||
                (l.TargetType == BudgetTargetType.AccountPrefix && (l.TargetCode.StartsWith("60") || l.TargetCode.StartsWith("61"))))
                .Sum(l => l.AnnualTotal), 2),
            b.CreatedAt, b.ApprovedAt)).ToList();
    }

    public async Task<BudgetVersionDetailDto> GetBudgetAsync(Guid budgetVersionId, CancellationToken ct = default)
    {
        var b = await db.BudgetVersions.AsNoTracking()
            .Include(v => v.Lines)
            .FirstOrDefaultAsync(v => v.Id == budgetVersionId, ct)
            ?? throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(b.TenantId, ct))
            throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(b.TenantId, ct);
        if (allowedYear.HasValue && b.FiscalYear != allowedYear.Value)
            throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        return ToDetailDto(b);
    }

    public async Task<BudgetVersionDetailDto> CreateBudgetAsync(CreateBudgetRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 150)
            throw DomainException.Validation("BUDGET_NAME_INVALID", "Naziv verzije budžeta mora imati između 2 i 150 znakova.");

        if (request.FiscalYear < 2000 || request.FiscalYear > 2100)
            throw DomainException.Validation("BUDGET_YEAR_INVALID", "Fiskalna godina mora biti između 2000 i 2100.");

        var dup = await db.BudgetVersions.AnyAsync(
            b => b.TenantId == request.TenantId && b.FiscalYear == request.FiscalYear && b.Name == name, ct);
        if (dup)
            throw DomainException.Conflict("BUDGET_EXISTS", $"Verzija budžeta '{name}' za {request.FiscalYear}. već postoji.");

        // Deaktiviraj prethodnu aktivnu verziju istog tipa za istu godinu
        var prevActive = await db.BudgetVersions
            .Where(b => b.TenantId == request.TenantId && b.FiscalYear == request.FiscalYear && b.VersionType == request.VersionType && b.IsActive)
            .ToListAsync(ct);
        foreach (var pa in prevActive) pa.IsActive = false;

        var entity = new BudgetVersion
        {
            TenantId = request.TenantId,
            FiscalYear = request.FiscalYear,
            Name = name,
            VersionType = request.VersionType,
            Status = BudgetStatus.Draft,
            IsActive = true,
            CreatedByUserId = currentUser.UserId ?? Guid.Empty,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.BudgetVersions.Add(entity);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("BudgetVersion", entity.Id.ToString(), "Created", entity.TenantId,
            changes: new { entity.FiscalYear, entity.Name, entity.VersionType }, ct: ct);

        return ToDetailDto(entity);
    }

    public async Task<BudgetVersionDetailDto> UpsertBudgetLinesAsync(UpsertBudgetLinesRequest request, CancellationToken ct = default)
    {
        var budget = await db.BudgetVersions
            .Include(b => b.Lines)
            .FirstOrDefaultAsync(b => b.Id == request.BudgetVersionId, ct)
            ?? throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(budget.TenantId, ct))
            throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        if (budget.Status == BudgetStatus.Approved)
            throw DomainException.PreconditionFailed("BUDGET_APPROVED_LOCKED",
                "Odobrena verzija budžeta ne može se mijenjati. Kreirajte novu verziju (npr. Rebalans / Reforecast).");

        // Sezonalne težine iz prethodne godine (ako bilo koja stavka traži sezonsku raspodjelu)
        decimal[]? priorRevWeights = null;
        if (request.Lines.Any(l => l.AnnualAmount.HasValue && l.UsePriorYearSeasonality))
        {
            var priorTrend = await controllingService.GetMonthlyTrendAsync(budget.TenantId, budget.FiscalYear - 1, ct);
            var revArr = priorTrend.OrderBy(t => t.Month).Select(t => Math.Abs(t.Revenue)).ToArray();
            if (revArr.Length == 12 && revArr.Sum() > 0m)
                priorRevWeights = revArr;
        }

        if (request.ReplaceAll && budget.Lines.Count > 0)
        {
            db.BudgetLines.RemoveRange(budget.Lines);
            budget.Lines.Clear();
        }

        foreach (var inp in request.Lines)
        {
            var code = inp.TargetCode?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(code)) continue;

            if (inp.TargetType == BudgetTargetType.PnlCategory)
                code = code.ToUpperInvariant();

            var dim = string.IsNullOrWhiteSpace(inp.DimensionCode) ? null : inp.DimensionCode.Trim();
            var label = string.IsNullOrWhiteSpace(inp.TargetLabel)
                ? (inp.TargetType == BudgetTargetType.PnlCategory
                    ? ManagementPnlEngine.CategoryMetadata.FirstOrDefault(c => c.Code == code).Label ?? code
                    : $"Konto {code}*")
                : inp.TargetLabel.Trim();

            decimal[] months;
            if (inp.AnnualAmount.HasValue)
            {
                months = BudgetAndForecastEngine.DistributeAnnualAmount(
                    inp.AnnualAmount.Value, inp.UsePriorYearSeasonality ? priorRevWeights : null);
            }
            else
            {
                months =
                [
                    Math.Round(inp.M01, 2), Math.Round(inp.M02, 2), Math.Round(inp.M03, 2), Math.Round(inp.M04, 2),
                    Math.Round(inp.M05, 2), Math.Round(inp.M06, 2), Math.Round(inp.M07, 2), Math.Round(inp.M08, 2),
                    Math.Round(inp.M09, 2), Math.Round(inp.M10, 2), Math.Round(inp.M11, 2), Math.Round(inp.M12, 2)
                ];
            }

            var existingLine = budget.Lines.FirstOrDefault(l =>
                l.TargetType == inp.TargetType &&
                string.Equals(l.TargetCode, code, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(l.DimensionCode, dim, StringComparison.OrdinalIgnoreCase));

            if (existingLine is null)
            {
                existingLine = new BudgetLine
                {
                    BudgetVersionId = budget.Id,
                    TenantId = budget.TenantId,
                    TargetType = inp.TargetType,
                    TargetCode = code,
                    TargetLabel = label,
                    DimensionCode = dim
                };
                budget.Lines.Add(existingLine);
                db.BudgetLines.Add(existingLine);
            }
            else
            {
                existingLine.TargetLabel = label;
            }

            existingLine.M01 = months[0]; existingLine.M02 = months[1]; existingLine.M03 = months[2]; existingLine.M04 = months[3];
            existingLine.M05 = months[4]; existingLine.M06 = months[5]; existingLine.M07 = months[6]; existingLine.M08 = months[7];
            existingLine.M09 = months[8]; existingLine.M10 = months[9]; existingLine.M11 = months[10]; existingLine.M12 = months[11];
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("BudgetVersion", budget.Id.ToString(), "LinesUpdated", budget.TenantId,
            changes: new { lineCount = budget.Lines.Count, request.ReplaceAll }, ct: ct);

        return ToDetailDto(budget);
    }

    public async Task<BudgetVersionDetailDto> ImportBudgetFromFileAsync(
        Guid budgetVersionId,
        Stream fileStream,
        string fileName,
        bool replaceAll = true,
        CancellationToken ct = default)
    {
        var parsed = budgetParser.Parse(fileStream, fileName);
        if (parsed.Count == 0)
            throw DomainException.Validation("BUDGET_FILE_EMPTY", "Fajl budžeta ne sadrži nijednu važeću stavku.");

        var inputs = parsed.Select(p => new BudgetLineInputDto(
            p.TargetType, p.TargetCode, p.TargetLabel, p.DimensionCode,
            null, false,
            p.M01, p.M02, p.M03, p.M04, p.M05, p.M06,
            p.M07, p.M08, p.M09, p.M10, p.M11, p.M12)).ToList();

        return await UpsertBudgetLinesAsync(new UpsertBudgetLinesRequest(budgetVersionId, replaceAll, inputs), ct);
    }

    public async Task<BudgetVersionDetailDto> ApproveBudgetAsync(Guid budgetVersionId, CancellationToken ct = default)
    {
        var budget = await db.BudgetVersions
            .Include(b => b.Lines)
            .FirstOrDefaultAsync(b => b.Id == budgetVersionId, ct)
            ?? throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(budget.TenantId, ct))
            throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        if (budget.Lines.Count == 0)
            throw DomainException.PreconditionFailed("BUDGET_EMPTY", "Nije moguće odobriti prazan budžet.");

        budget.Status = BudgetStatus.Approved;
        budget.IsActive = true;
        budget.ApprovedByUserId = currentUser.UserId;
        budget.ApprovedAt = DateTimeOffset.UtcNow;

        var others = await db.BudgetVersions
            .Where(b => b.TenantId == budget.TenantId && b.FiscalYear == budget.FiscalYear && b.VersionType == budget.VersionType && b.Id != budget.Id && b.IsActive)
            .ToListAsync(ct);
        foreach (var o in others) o.IsActive = false;

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("BudgetVersion", budget.Id.ToString(), "Approved", budget.TenantId,
            changes: new { budget.Name, budget.FiscalYear }, ct: ct);

        return ToDetailDto(budget);
    }

    public async Task DeleteBudgetAsync(Guid budgetVersionId, CancellationToken ct = default)
    {
        var budget = await db.BudgetVersions.FirstOrDefaultAsync(b => b.Id == budgetVersionId, ct)
            ?? throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(budget.TenantId, ct))
            throw DomainException.NotFound("BUDGET_NOT_FOUND", "Verzija budžeta nije pronađena.");

        db.BudgetVersions.Remove(budget);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("BudgetVersion", budget.Id.ToString(), "Deleted", budget.TenantId,
            changes: new { budget.Name, budget.FiscalYear }, ct: ct);
    }

    // ─── Plan vs. Ostvarenje (Variance Analysis) ─────────────────────────────────────

    public async Task<VarianceAnalysisDto> GetVarianceAnalysisAsync(
        Guid tenantId,
        int fiscalYear,
        Guid? budgetVersionId = null,
        string scope = "YTD",
        int? month = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && fiscalYear != allowedYear.Value)
            throw DomainException.Forbidden("AUDITOR_YEAR_RESTRICTED", $"Revizorski pristup je ograničen na fiskalnu godinu {allowedYear.Value}.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var budget = budgetVersionId.HasValue
            ? await db.BudgetVersions.AsNoTracking().Include(b => b.Lines)
                .FirstOrDefaultAsync(b => b.Id == budgetVersionId.Value && b.TenantId == tenantId, ct)
            : await db.BudgetVersions.AsNoTracking().Include(b => b.Lines)
                .Where(b => b.TenantId == tenantId && b.FiscalYear == fiscalYear)
                .OrderByDescending(b => b.IsActive)
                .ThenByDescending(b => b.Status == BudgetStatus.Approved)
                .ThenByDescending(b => b.CreatedAt)
                .FirstOrDefaultAsync(ct);

        if (budget is null)
            throw DomainException.NotFound("BUDGET_NOT_FOUND", $"Za {fiscalYear}. godinu nije pronađen nijedan budžet. Kreirajte budžet prije analize odstupanja.");

        var rules = await controllingService.LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
        var monthly = await controllingService.LoadMonthlyAccountFlowsAsync(tenant.Id, fiscalYear, ct);

        var cleanScope = (scope ?? "YTD").Trim().ToUpperInvariant() switch
        {
            "MONTH" => "Month",
            "FULLYEAR" or "FY" or "YEAR" => "FullYear",
            _ => "YTD"
        };

        var availableMonths = monthly.ByYearMonth.Keys.Where(k => k.Year == fiscalYear).Select(k => k.Month).ToList();
        var effectiveMonth = month ?? (availableMonths.Count > 0 ? availableMonths.Max() : 12);

        IReadOnlyList<AccountFlowItem> actualFlows;
        if (cleanScope == "Month")
        {
            actualFlows = monthly.ByYearMonth.TryGetValue((fiscalYear, effectiveMonth), out var mf) ? mf : [];
        }
        else if (cleanScope == "YTD")
        {
            actualFlows = MergeYearMonths(monthly, fiscalYear, 1, effectiveMonth);
        }
        else
        {
            actualFlows = MergeYearMonths(monthly, fiscalYear, 1, 12);
        }

        // Fallback na godišnji bruto bilans ako nema mjesečnih serija za FullYear/YTD
        if (actualFlows.Count == 0 && cleanScope != "Month")
        {
            var annualPeriod = await db.FiscalPeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == tenant.Id && p.Year == fiscalYear && p.Month == 0, ct);
            if (annualPeriod is not null)
            {
                var tbLines = await controllingService.GetActiveTrialBalanceLinesAsync(tenant.Id, annualPeriod.Id, ct);
                actualFlows = ManagementPnlEngine.FromTrialBalanceLines(tbLines);
            }
        }

        return BudgetAndForecastEngine.ComputeVariance(
            tenant.Id, tenant.Name, tenant.Currency, fiscalYear,
            budget, cleanScope, cleanScope == "FullYear" ? null : effectiveMonth,
            actualFlows, rules);
    }

    // ─── Rolling Forecast (YTD + Plan) ───────────────────────────────────────────────

    public async Task<RollingForecastDto> GetRollingForecastAsync(
        Guid tenantId,
        int fiscalYear,
        int? actualThroughMonth = null,
        Guid? budgetVersionId = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && fiscalYear != allowedYear.Value)
            throw DomainException.Forbidden("AUDITOR_YEAR_RESTRICTED", $"Revizorski pristup je ograničen na fiskalnu godinu {allowedYear.Value}.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var budget = budgetVersionId.HasValue
            ? await db.BudgetVersions.AsNoTracking().Include(b => b.Lines)
                .FirstOrDefaultAsync(b => b.Id == budgetVersionId.Value && b.TenantId == tenantId, ct)
            : await db.BudgetVersions.AsNoTracking().Include(b => b.Lines)
                .Where(b => b.TenantId == tenantId && b.FiscalYear == fiscalYear)
                .OrderByDescending(b => b.VersionType == BudgetVersionType.Reforecast)
                .ThenByDescending(b => b.IsActive)
                .ThenByDescending(b => b.CreatedAt)
                .FirstOrDefaultAsync(ct);

        var rules = await controllingService.LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
        var monthly = await controllingService.LoadMonthlyAccountFlowsAsync(tenant.Id, fiscalYear, ct);

        var actualByMonth = new Dictionary<int, Dictionary<string, decimal>>();
        for (var m = 1; m <= 12; m++)
        {
            if (monthly.ByYearMonth.TryGetValue((fiscalYear, m), out var flows) && flows.Count > 0)
                actualByMonth[m] = ManagementPnlEngine.AggregateCategories(flows, rules);
        }

        var cutoff = actualThroughMonth ?? (actualByMonth.Count > 0 ? actualByMonth.Keys.Max() : 0);

        // Prošla godina za uporedbu
        Dictionary<string, decimal>? priorYearCats = null;
        var pyFlows = MergeYearMonths(monthly, fiscalYear - 1, 1, 12);
        if (pyFlows.Count > 0)
        {
            priorYearCats = ManagementPnlEngine.AggregateCategories(pyFlows, rules);
        }
        else
        {
            var pyAnnual = await db.FiscalPeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == tenant.Id && p.Year == fiscalYear - 1 && p.Month == 0, ct);
            if (pyAnnual is not null)
            {
                var pyTb = await controllingService.GetActiveTrialBalanceLinesAsync(tenant.Id, pyAnnual.Id, ct);
                if (pyTb.Count > 0)
                    priorYearCats = ManagementPnlEngine.AggregateCategories(ManagementPnlEngine.FromTrialBalanceLines(pyTb), rules);
            }
        }

        return BudgetAndForecastEngine.ComputeRollingForecast(
            tenant.Id, tenant.Name, tenant.Currency, fiscalYear, cutoff,
            budget, actualByMonth, priorYearCats, rules);
    }

    // ─── Šta-ako (What-If) simulator & scenariji ─────────────────────────────────────

    public async Task<WhatIfSimulationResultDto> SimulateWhatIfAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        WhatIfParametersDto parameters,
        CancellationToken ct = default)
    {
        var basePnl = await controllingService.GetManagementPnlAsync(tenantId, fiscalPeriodId, "Period", null, ct: ct);

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        decimal baselineCash = 0m;
        try
        {
            var bs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, null, ct);
            var cashAop = bs.Jurisdiction == Jurisdiction.RS ? "012" : "010";
            baselineCash = bs.Lines.FirstOrDefault(l => l.AopCode == cashAop)?.CurrentAmount ?? 0m;
        }
        catch
        {
            // ako nema bilansa stanja, bazna gotovina je 0
        }

        var days = period.Month > 0 ? DateTime.DaysInMonth(period.Year, period.Month) : 365;
        return BudgetAndForecastEngine.SimulateWhatIf(basePnl, baselineCash, days, parameters);
    }

    public async Task<IReadOnlyList<WhatIfScenarioDto>> ListScenariosAsync(
        Guid tenantId,
        Guid? fiscalPeriodId = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        var q = db.WhatIfScenarios.AsNoTracking()
            .Include(s => s.FiscalPeriod)
            .Where(s => s.TenantId == tenantId);

        if (allowedYear.HasValue) q = q.Where(s => s.FiscalPeriod.Year == allowedYear.Value);
        if (fiscalPeriodId.HasValue) q = q.Where(s => s.FiscalPeriodId == fiscalPeriodId.Value);

        var items = await q.OrderByDescending(s => s.CreatedAt).Take(100).ToListAsync(ct);
        return items.Select(ToScenarioDto).ToList();
    }

    public async Task<WhatIfScenarioDto> SaveScenarioAsync(SaveWhatIfScenarioRequest request, CancellationToken ct = default)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 150)
            throw DomainException.Validation("SCENARIO_NAME_INVALID", "Naziv scenarija mora imati između 2 i 150 znakova.");

        var sim = await SimulateWhatIfAsync(request.TenantId, request.FiscalPeriodId, request.Parameters, ct);

        var entity = new WhatIfScenario
        {
            TenantId = request.TenantId,
            FiscalPeriodId = request.FiscalPeriodId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            ParametersJson = JsonSerializer.Serialize(request.Parameters, JsonOpts),
            ResultSummaryJson = JsonSerializer.Serialize(sim, JsonOpts),
            CreatedByUserId = currentUser.UserId ?? Guid.Empty,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.WhatIfScenarios.Add(entity);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("WhatIfScenario", entity.Id.ToString(), "Created", entity.TenantId,
            changes: new { entity.Name, sim.SimulatedEbitda, sim.SimulatedEndingCash }, ct: ct);

        return ToScenarioDto(entity);
    }

    public async Task DeleteScenarioAsync(Guid scenarioId, CancellationToken ct = default)
    {
        var entity = await db.WhatIfScenarios.FirstOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw DomainException.NotFound("SCENARIO_NOT_FOUND", "Scenario nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(entity.TenantId, ct))
            throw DomainException.NotFound("SCENARIO_NOT_FOUND", "Scenario nije pronađen.");

        db.WhatIfScenarios.Remove(entity);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("WhatIfScenario", entity.Id.ToString(), "Deleted", entity.TenantId,
            changes: new { entity.Name }, ct: ct);
    }

    private static IReadOnlyList<AccountFlowItem> MergeYearMonths(ControllingService.MonthlyFlowsStore store, int year, int fromMonth, int toMonth)
    {
        var map = new Dictionary<string, (string Name, decimal D, decimal C)>(StringComparer.OrdinalIgnoreCase);
        for (var m = fromMonth; m <= toMonth; m++)
        {
            if (!store.ByYearMonth.TryGetValue((year, m), out var list)) continue;
            foreach (var f in list)
            {
                if (map.TryGetValue(f.AccountCode, out var cur))
                    map[f.AccountCode] = (cur.Name, Math.Round(cur.D + f.Debit, 2), Math.Round(cur.C + f.Credit, 2));
                else
                    map[f.AccountCode] = (f.AccountName, f.Debit, f.Credit);
            }
        }
        return map.Select(kv => new AccountFlowItem(kv.Key, kv.Value.Name, kv.Value.D, kv.Value.C)).ToList();
    }

    private static BudgetVersionDetailDto ToDetailDto(BudgetVersion b) =>
        new(
            b.Id, b.TenantId, b.FiscalYear, b.Name, b.VersionType.ToString(), b.Status.ToString(), b.IsActive,
            b.CreatedAt, b.ApprovedAt,
            b.Lines
                .OrderBy(l => l.TargetType)
                .ThenBy(l => l.TargetCode)
                .Select(l => new BudgetLineDto(
                    l.Id, l.TargetType.ToString(), l.TargetCode, l.TargetLabel, l.DimensionCode,
                    l.M01, l.M02, l.M03, l.M04, l.M05, l.M06, l.M07, l.M08, l.M09, l.M10, l.M11, l.M12,
                    Math.Round(l.AnnualTotal, 2)))
                .ToList());

    private static WhatIfScenarioDto ToScenarioDto(WhatIfScenario s)
    {
        var p = JsonSerializer.Deserialize<WhatIfParametersDto>(s.ParametersJson, JsonOpts) ?? new WhatIfParametersDto();
        var r = JsonSerializer.Deserialize<WhatIfSimulationResultDto>(s.ResultSummaryJson, JsonOpts)!;
        return new WhatIfScenarioDto(s.Id, s.TenantId, s.FiscalPeriodId, s.Name, s.Description, p, r, s.CreatedAt);
    }
}
