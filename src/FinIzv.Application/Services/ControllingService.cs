using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record DrillDownEntryDto(
    Guid Id,
    string AccountCode,
    DateOnly PostingDate,
    string DocumentNumber,
    string? PartnerName,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal ImpactAmount,
    string? ProfitCenter,
    string? CostCenter,
    string? ProjectCode);

public sealed record DrillDownResultDto(
    Guid TenantId,
    string PeriodLabel,
    string FilterDescription,
    IReadOnlyList<string> AccountPrefixes,
    int TotalCount,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetAmount,
    bool HasLedgerData,
    IReadOnlyList<DrillDownEntryDto> Entries);

public sealed record SavePnlRulesRequest(
    Guid TenantId,
    IReadOnlyList<PnlRuleDefinition> Rules);

public sealed record ReviewAnomalyRequest(
    Guid TenantId,
    Guid FiscalPeriodId,
    string AnomalyKey,
    AnomalyReviewStatus Status,
    string? Comment);

public sealed record SaveKpiThresholdsRequest(
    Guid TenantId,
    IReadOnlyList<KpiThresholdUpdateItem> Items);

public sealed record KpiThresholdUpdateItem(
    string MetricKey,
    bool HigherIsBetter,
    decimal GreenThreshold,
    decimal YellowThreshold);

public sealed record ControllingDimensionDto(
    Guid Id,
    Guid TenantId,
    string DimensionType,
    string Code,
    string Name,
    decimal? Headcount,
    bool IsOverheadCenter,
    bool IsActive);

public sealed record UpsertDimensionRequest(
    Guid TenantId,
    DimensionType DimensionType,
    string Code,
    string Name,
    decimal? Headcount = null,
    bool IsOverheadCenter = false,
    bool IsActive = true);

public sealed record OverheadAllocationRuleDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? SourceCostCenter,
    string? SourceAccountPrefixes,
    string Method,
    IReadOnlyDictionary<string, decimal> FixedWeights,
    bool IsActive);

public sealed record UpsertAllocationRuleRequest(
    Guid? Id,
    Guid TenantId,
    string Name,
    string? SourceCostCenter,
    string? SourceAccountPrefixes,
    OverheadAllocationMethod Method,
    Dictionary<string, decimal>? FixedWeights = null,
    bool IsActive = true);

/// <summary>
/// Centralni BI / Controlling servis: Upravljački P&amp;L, Cost Waterfall, MoM/YoY/YTD/LTM serije,
/// Drill-down do stavki glavne knjige, Executive KPI semafori, Obrtni kapital (CCC), rolling anomalije i profitni centri.
/// </summary>
public sealed class ControllingService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    AccountingEngineService accountingEngine,
    LedgerService ledgerService,
    IAuditService audit)
{
    private static readonly string[] MonthLabels =
        ["", "Jan", "Feb", "Mar", "Apr", "Maj", "Jun", "Jul", "Avg", "Sep", "Okt", "Nov", "Dec"];

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ─── 5A: Upravljački P&L, Cost Waterfall, Mjesečne serije, Drill-down, Pravila ───

    public async Task<ManagementPnlResultDto> GetManagementPnlAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string mode = "Period",
        int? month = null,
        string? profitCenter = null,
        string? costCenter = null,
        string? projectCode = null,
        CancellationToken ct = default)
    {
        var (tenant, period) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var rules = await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
        var cleanMode = NormalizeMode(mode);

        var periodMonth = period.Month > 0 ? (int?)period.Month : null;

        // Ako je zatražen filter po dimenziji, koristimo direktno glavnu knjigu
        var hasDimFilter = !string.IsNullOrWhiteSpace(profitCenter) || !string.IsNullOrWhiteSpace(costCenter) || !string.IsNullOrWhiteSpace(projectCode);
        if (hasDimFilter)
        {
            var dimEntries = await QueryFilteredLedgerEntriesAsync(tenant.Id, period.Year, month ?? periodMonth, cleanMode, profitCenter, costCenter, projectCode, ct);
            var flows = ManagementPnlEngine.FromLedgerEntries(dimEntries);
            var dimLabel = string.Join(" · ", new[] { profitCenter, costCenter, projectCode }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return ManagementPnlEngine.ComputePnl(
                tenant.Id, tenant.Name, tenant.Currency,
                $"{period.DisplayLabel} ({dimLabel})", cleanMode, "Ledger", null, flows, null, rules);
        }

        // Ako je mode == Period i nema eksplicitnog mjeseca, koristi aktivni bruto bilans perioda (ili GL ako je period mjesečni i nema TB)
        if (cleanMode == "Period" && !month.HasValue)
        {
            var tbLines = await GetActiveTrialBalanceLinesAsync(tenant.Id, period.Id, ct);
            if (tbLines.Count > 0)
            {
                var prevPeriod = await FindPreviousComparablePeriodAsync(tenant.Id, period, ct);
                IReadOnlyList<AccountFlowItem>? prevFlows = null;
                string? cmpLabel = null;
                if (prevPeriod is not null)
                {
                    var prevTb = await GetActiveTrialBalanceLinesAsync(tenant.Id, prevPeriod.Id, ct);
                    if (prevTb.Count > 0)
                    {
                        prevFlows = ManagementPnlEngine.FromTrialBalanceLines(prevTb);
                        cmpLabel = prevPeriod.DisplayLabel;
                    }
                }
                return ManagementPnlEngine.ComputePnl(
                    tenant.Id, tenant.Name, tenant.Currency,
                    period.DisplayLabel, "Period", "TrialBalance", cmpLabel,
                    ManagementPnlEngine.FromTrialBalanceLines(tbLines), prevFlows, rules);
            }
        }

        // Za MoM, YoY, YTD, LTM (ili eksplicitni mjesec) koristimo mjesečne serije (GL primarno, mjesečni TB kao fallback)
        var monthly = await LoadMonthlyAccountFlowsAsync(tenant.Id, period.Year, ct);
        var targetMonth = month ?? periodMonth ?? ResolveLatestAvailableMonth(monthly, period.Year);

        IReadOnlyList<AccountFlowItem> currentFlows;
        IReadOnlyList<AccountFlowItem>? compareFlows = null;
        string periodLabel;
        string? compareLabel = null;
        string sourceLabel = monthly.DataSource;

        if (cleanMode == "MoM")
        {
            currentFlows = GetMonthFlows(monthly, period.Year, targetMonth);
            var (py, pm) = targetMonth == 1 ? (period.Year - 1, 12) : (period.Year, targetMonth - 1);
            compareFlows = GetMonthFlows(monthly, py, pm);
            if (compareFlows.Count == 0) compareFlows = null;
            periodLabel = $"{MonthLabels[targetMonth]} {period.Year}";
            compareLabel = compareFlows is not null ? $"{MonthLabels[pm]} {py} (MoM)" : null;
        }
        else if (cleanMode == "YoY")
        {
            currentFlows = GetMonthFlows(monthly, period.Year, targetMonth);
            compareFlows = GetMonthFlows(monthly, period.Year - 1, targetMonth);
            if (compareFlows.Count == 0) compareFlows = null;
            periodLabel = $"{MonthLabels[targetMonth]} {period.Year}";
            compareLabel = compareFlows is not null ? $"{MonthLabels[targetMonth]} {period.Year - 1} (YoY)" : null;
        }
        else if (cleanMode == "YTD")
        {
            currentFlows = MergeMonthRangeFlows(monthly, period.Year, 1, targetMonth);
            compareFlows = MergeMonthRangeFlows(monthly, period.Year - 1, 1, targetMonth);
            if (compareFlows.Count == 0) compareFlows = null;
            periodLabel = $"YTD Jan–{MonthLabels[targetMonth]} {period.Year}";
            compareLabel = compareFlows is not null ? $"YTD Jan–{MonthLabels[targetMonth]} {period.Year - 1}" : null;
        }
        else if (cleanMode == "LTM")
        {
            var ltmMonths = BuildTrailing12Months(period.Year, targetMonth);
            var priorLtmMonths = BuildTrailing12Months(period.Year - 1, targetMonth);
            currentFlows = MergeExplicitMonths(monthly, ltmMonths);
            compareFlows = MergeExplicitMonths(monthly, priorLtmMonths);
            if (compareFlows.Count == 0) compareFlows = null;
            periodLabel = $"LTM (zadnjih 12 mj. do {MonthLabels[targetMonth]} {period.Year})";
            compareLabel = compareFlows is not null ? $"Prethodnih LTM do {MonthLabels[targetMonth]} {period.Year - 1}" : null;
        }
        else // Period sa eksplicitnim mjesecom
        {
            currentFlows = GetMonthFlows(monthly, period.Year, targetMonth);
            periodLabel = $"{MonthLabels[targetMonth]} {period.Year}";
        }

        // Ako za taj period nema mjesečnih GL/TB podataka, padni nazad na aktivni TB perioda
        if (currentFlows.Count == 0)
        {
            var tbLines = await GetActiveTrialBalanceLinesAsync(tenant.Id, period.Id, ct);
            currentFlows = ManagementPnlEngine.FromTrialBalanceLines(tbLines);
            sourceLabel = "TrialBalance";
            periodLabel = period.DisplayLabel;
        }

        return ManagementPnlEngine.ComputePnl(
            tenant.Id, tenant.Name, tenant.Currency,
            periodLabel, cleanMode, sourceLabel, compareLabel,
            currentFlows, compareFlows, rules);
    }

    public async Task<CostWaterfallResultDto> GetCostWaterfallAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string mode = "Period",
        int? month = null,
        CancellationToken ct = default)
    {
        var (tenant, _) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var rules = await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
        var pnl = await GetManagementPnlAsync(tenantId, fiscalPeriodId, mode, month, ct: ct);
        return ManagementPnlEngine.ComputeCostWaterfall(pnl, rules);
    }

    public async Task<IReadOnlyList<MonthlyPnlPointDto>> GetMonthlyTrendAsync(
        Guid tenantId,
        int fiscalYear,
        CancellationToken ct = default)
    {
        var tenant = await ResolveTenantAndYearGuardAsync(tenantId, fiscalYear, ct);
        var rules = await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
        var monthly = await LoadMonthlyAccountFlowsAsync(tenant.Id, fiscalYear, ct);
        var result = new List<MonthlyPnlPointDto>(12);

        for (var m = 1; m <= 12; m++)
        {
            var flows = GetMonthFlows(monthly, fiscalYear, m);
            var pnl = ManagementPnlEngine.ComputePnl(
                tenant.Id, tenant.Name, tenant.Currency,
                $"{MonthLabels[m]} {fiscalYear}", "Month", monthly.DataSource, null, flows, null, rules);
            result.Add(new MonthlyPnlPointDto(
                fiscalYear, m, $"{MonthLabels[m]} {fiscalYear}",
                flows.Count > 0 ? monthly.DataSource : "None",
                pnl.Revenue, pnl.Cogs, pnl.GrossProfit, pnl.TotalOpex,
                pnl.Ebitda, pnl.Ebit, pnl.NetProfit,
                pnl.EbitdaMarginPct, pnl.NetMarginPct));
        }

        return result;
    }

    public async Task<DrillDownResultDto> DrillDownAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string? pnlCategory = null,
        string? aopCode = null,
        string? accountPrefixes = null,
        int? month = null,
        string? profitCenter = null,
        string? costCenter = null,
        string? projectCode = null,
        int limit = 500,
        CancellationToken ct = default)
    {
        var (tenant, period) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var prefixes = new List<string>();
        string filterDesc;

        if (!string.IsNullOrWhiteSpace(accountPrefixes))
        {
            prefixes.AddRange(accountPrefixes.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            filterDesc = $"Konta: {string.Join(", ", prefixes)}";
        }
        else if (!string.IsNullOrWhiteSpace(pnlCategory))
        {
            var rules = await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
            prefixes.AddRange(ManagementPnlEngine.GetPrefixesForCategory(pnlCategory.Trim(), rules));
            filterDesc = $"Upravljačka pozicija: {pnlCategory}";
        }
        else if (!string.IsNullOrWhiteSpace(aopCode))
        {
            var mappedPrefixes = await db.AccountMappings.AsNoTracking()
                .Include(m => m.SchemaLine)
                .Where(m => (m.TenantId == tenant.Id || m.TenantId == null) && m.SchemaLine.AopCode == aopCode.Trim())
                .Select(m => m.AccountPattern.TrimEnd('*'))
                .Distinct()
                .ToListAsync(ct);
            prefixes.AddRange(mappedPrefixes.Where(p => !string.IsNullOrWhiteSpace(p)));
            filterDesc = $"AOP pozicija: {aopCode}";
        }
        else
        {
            filterDesc = "Sva knjiženja perioda";
        }

        // Učitaj stavke glavne knjige za period ili godinu (ako je GL uvezen pod godišnjim periodom)
        var periodIds = await db.FiscalPeriods.AsNoTracking()
            .Where(p => p.TenantId == tenant.Id && p.Year == period.Year)
            .Select(p => p.Id)
            .ToListAsync(ct);

        var query = db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenant.Id && (e.FiscalPeriodId == period.Id || periodIds.Contains(e.FiscalPeriodId)));

        var effectiveMonth = month ?? (period.Month > 0 ? (int?)period.Month : null);
        if (effectiveMonth.HasValue)
        {
            var start = new DateOnly(period.Year, effectiveMonth.Value, 1);
            var end = start.AddMonths(1).AddDays(-1);
            query = query.Where(e => e.PostingDate >= start && e.PostingDate <= end);
        }

        if (!string.IsNullOrWhiteSpace(profitCenter))
            query = query.Where(e => e.ProfitCenter == profitCenter.Trim());
        if (!string.IsNullOrWhiteSpace(costCenter))
            query = query.Where(e => e.CostCenter == costCenter.Trim());
        if (!string.IsNullOrWhiteSpace(projectCode))
            query = query.Where(e => e.ProjectCode == projectCode.Trim());

        var candidates = await query.ToListAsync(ct);
        var hasAnyLedger = candidates.Count > 0;

        if (prefixes.Count > 0)
        {
            candidates = candidates
                .Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var clamped = Math.Clamp(limit, 1, 500);
        var ordered = candidates
            .OrderByDescending(e => Math.Max(Math.Abs(e.Debit), Math.Abs(e.Credit)))
            .ThenByDescending(e => e.PostingDate)
            .Take(clamped)
            .Select(e => new DrillDownEntryDto(
                e.Id, e.AccountCode, e.PostingDate, e.DocumentNumber, e.PartnerName, e.Description,
                e.Debit, e.Credit, Math.Round(e.Debit - e.Credit, 2),
                e.ProfitCenter, e.CostCenter, e.ProjectCode))
            .ToList();

        var totalDebit = Math.Round(candidates.Sum(e => e.Debit), 2);
        var totalCredit = Math.Round(candidates.Sum(e => e.Credit), 2);

        return new DrillDownResultDto(
            tenant.Id,
            effectiveMonth.HasValue ? $"{MonthLabels[effectiveMonth.Value]} {period.Year}" : period.DisplayLabel,
            filterDesc, prefixes, candidates.Count, totalDebit, totalCredit,
            Math.Round(totalDebit - totalCredit, 2), hasAnyLedger, ordered);
    }

    public async Task<IReadOnlyList<PnlRuleDefinition>> GetPnlRulesAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        return await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
    }

    public async Task<IReadOnlyList<PnlRuleDefinition>> SavePnlRulesAsync(SavePnlRulesRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (request.Rules is null || request.Rules.Count == 0)
            throw DomainException.Validation("PNL_RULES_EMPTY", "Unesite najmanje jedno pravilo mapiranja.");

        var existing = await db.ManagementPnlRules.Where(r => r.TenantId == request.TenantId).ToListAsync(ct);
        db.ManagementPnlRules.RemoveRange(existing);

        var now = DateTimeOffset.UtcNow;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var saved = new List<PnlRuleDefinition>();

        foreach (var r in request.Rules)
        {
            var prefix = r.AccountPrefix?.Trim() ?? string.Empty;
            var cat = r.CategoryCode?.Trim().ToUpperInvariant() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(prefix) || string.IsNullOrWhiteSpace(cat) || !seen.Add(prefix))
                continue;

            var label = string.IsNullOrWhiteSpace(r.CategoryLabel)
                ? ManagementPnlEngine.CategoryMetadata.FirstOrDefault(c => c.Code == cat).Label ?? cat
                : r.CategoryLabel.Trim();

            db.ManagementPnlRules.Add(new ManagementPnlRule
            {
                TenantId = request.TenantId,
                CategoryCode = cat,
                CategoryLabel = label,
                AccountPrefix = prefix,
                SortOrder = r.SortOrder,
                UpdatedAt = now
            });
            saved.Add(new PnlRuleDefinition(cat, label, prefix, r.SortOrder));
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("ManagementPnlRule", request.TenantId.ToString(), "Updated", request.TenantId,
            changes: new { rulesCount = saved.Count }, ct: ct);

        return saved.OrderBy(r => r.SortOrder).ThenBy(r => r.AccountPrefix).ToList();
    }

    // ─── 5A/5B: Rolling anomalije + revizorski pregled ────────────────────────────────

    public async Task<IReadOnlyList<EnhancedAnomalyDto>> GetRollingAnomaliesAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        decimal thresholdPct = 20m,
        CancellationToken ct = default)
    {
        var (tenant, period) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var tbLines = await GetActiveTrialBalanceLinesAsync(tenant.Id, period.Id, ct);

        var monthly = await LoadMonthlyAccountFlowsAsync(tenant.Id, period.Year, ct);
        var targetMonth = period.Month > 0 ? period.Month : ResolveLatestAvailableMonth(monthly, period.Year);

        var curMonthFlows = GetMonthFlows(monthly, period.Year, targetMonth)
            .ToDictionary(f => f.AccountCode, f => Math.Abs(f.Debit - f.Credit), StringComparer.OrdinalIgnoreCase);

        // Prosjek prethodnih 3–6 mjeseci (ili prethodnog uporednog TB-a ako nema mjesečnih serija)
        var priorAvg = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var priorBuckets = new Dictionary<string, List<decimal>>(StringComparer.OrdinalIgnoreCase);

        for (var offset = 1; offset <= 6; offset++)
        {
            var dt = new DateOnly(period.Year, targetMonth, 1).AddMonths(-offset);
            var mFlows = GetMonthFlows(monthly, dt.Year, dt.Month);
            foreach (var f in mFlows)
            {
                if (!priorBuckets.TryGetValue(f.AccountCode, out var list))
                {
                    list = [];
                    priorBuckets[f.AccountCode] = list;
                }
                list.Add(Math.Abs(f.Debit - f.Credit));
            }
        }

        foreach (var (acc, vals) in priorBuckets)
        {
            if (vals.Count > 0)
                priorAvg[acc] = Math.Round(vals.Average(), 2);
        }

        // Ako nema mjesečnih podataka, uporedi trenutni TB sa prethodnim TB periodom
        if (curMonthFlows.Count == 0 && tbLines.Count > 0)
        {
            foreach (var l in tbLines)
                curMonthFlows[l.AccountCode] = Math.Abs(l.CloseDebit - l.CloseCredit);

            var prevPeriod = await FindPreviousComparablePeriodAsync(tenant.Id, period, ct);
            if (prevPeriod is not null)
            {
                var prevLines = await GetActiveTrialBalanceLinesAsync(tenant.Id, prevPeriod.Id, ct);
                foreach (var pl in prevLines)
                    priorAvg[pl.AccountCode] = Math.Abs(pl.CloseDebit - pl.CloseCredit);
            }
        }

        var reviews = await db.AnomalyReviews.AsNoTracking()
            .Where(r => r.TenantId == tenant.Id && r.FiscalPeriodId == period.Id)
            .ToDictionaryAsync(r => r.AnomalyKey, StringComparer.OrdinalIgnoreCase, ct);

        return ExecutiveControllingEngine.DetectRollingAnomalies(
            tenant.Jurisdiction, tbLines, curMonthFlows, priorAvg, reviews, Math.Clamp(thresholdPct, 5m, 200m));
    }

    public async Task<AnomalyReview> ReviewAnomalyAsync(ReviewAnomalyRequest request, CancellationToken ct = default)
    {
        var (_, period) = await ResolveTenantAndPeriodAsync(request.TenantId, request.FiscalPeriodId, ct);
        if (string.IsNullOrWhiteSpace(request.AnomalyKey))
            throw DomainException.Validation("ANOMALY_KEY_REQUIRED", "Oznaka anomalije je obavezna.");

        var key = request.AnomalyKey.Trim();
        var existing = await db.AnomalyReviews
            .FirstOrDefaultAsync(r => r.TenantId == request.TenantId && r.FiscalPeriodId == period.Id && r.AnomalyKey == key, ct);

        if (existing is null)
        {
            existing = new AnomalyReview
            {
                TenantId = request.TenantId,
                FiscalPeriodId = period.Id,
                AnomalyKey = key,
                Status = request.Status,
                Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim(),
                ReviewedByUserId = currentUser.UserId ?? Guid.Empty,
                ReviewedAt = DateTimeOffset.UtcNow
            };
            db.AnomalyReviews.Add(existing);
        }
        else
        {
            existing.Status = request.Status;
            existing.Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
            existing.ReviewedByUserId = currentUser.UserId ?? Guid.Empty;
            existing.ReviewedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("AnomalyReview", existing.Id.ToString(), request.Status.ToString(), request.TenantId,
            reason: existing.Comment, changes: new { key, status = request.Status.ToString() }, ct: ct);
        return existing;
    }

    // ─── 5B: Executive KPI semafori, Obrtni kapital (CCC), Board Pack ────────────────

    public async Task<ExecutiveKpiDashboardDto> GetExecutiveKpisAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var (tenant, period) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var bs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, compareFiscalPeriodId, ct);
        var bu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, compareFiscalPeriodId, ct);

        FinancialStatementResult? prevBs = null;
        FinancialStatementResult? prevBu = null;
        string? compareLabel = null;

        var effectiveCompareId = compareFiscalPeriodId ?? (await FindPreviousComparablePeriodAsync(tenant.Id, period, ct))?.Id;
        if (effectiveCompareId.HasValue)
        {
            try
            {
                prevBs = await accountingEngine.ComputeStatementAsync(tenantId, effectiveCompareId.Value, StatementType.BalanceSheet, null, ct);
                prevBu = await accountingEngine.ComputeStatementAsync(tenantId, effectiveCompareId.Value, StatementType.IncomeStatement, null, ct);
                compareLabel = prevBs.PeriodLabel;
            }
            catch
            {
                // uporedni period možda nema bruto bilans
            }
        }

        var tbLines = await GetActiveTrialBalanceLinesAsync(tenant.Id, period.Id, ct);
        var thresholds = await LoadThresholdsAsync(tenant.Id, ct);
        var periodDays = period.Month > 0 ? DateTime.DaysInMonth(period.Year, period.Month) : 365;

        // Pokušaj izračunati LTM EBITDA za precizniji Neto dug / EBITDA
        decimal? ltmEbitda = null;
        try
        {
            var monthly = await LoadMonthlyAccountFlowsAsync(tenant.Id, period.Year, ct);
            var targetMonth = period.Month > 0 ? period.Month : ResolveLatestAvailableMonth(monthly, period.Year);
            var ltmMonths = BuildTrailing12Months(period.Year, targetMonth);
            var availableCount = ltmMonths.Count(ym => monthly.ByYearMonth.ContainsKey(ym));
            if (availableCount >= 6)
            {
                var ltmFlows = MergeExplicitMonths(monthly, ltmMonths);
                var rules = await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);
                var ltmPnl = ManagementPnlEngine.ComputePnl(tenant.Id, tenant.Name, tenant.Currency, "LTM", "LTM", monthly.DataSource, null, ltmFlows, null, rules);
                // Ako ima 6–11 mjeseci, skaliraj na 12
                ltmEbitda = availableCount == 12
                    ? ltmPnl.Ebitda
                    : Math.Round(ltmPnl.Ebitda * 12m / availableCount, 2);
            }
        }
        catch
        {
            // fallback na anualiziranu EBITDA perioda
        }

        return ExecutiveControllingEngine.ComputeExecutiveKpis(
            tenant.Id, tenant.Name, tenant.Currency, period.DisplayLabel, compareLabel,
            bs, bu, prevBs, prevBu, tbLines, ltmEbitda, periodDays, thresholds);
    }

    public async Task<IReadOnlyList<KpiThresholdDto>> GetKpiThresholdsAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");
        return await LoadThresholdsAsync(tenantId, ct);
    }

    public async Task<IReadOnlyList<KpiThresholdDto>> SaveKpiThresholdsAsync(SaveKpiThresholdsRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var existing = await db.KpiThresholdConfigs
            .Where(k => k.TenantId == request.TenantId)
            .ToDictionaryAsync(k => k.MetricKey, StringComparer.OrdinalIgnoreCase, ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var item in request.Items)
        {
            if (string.IsNullOrWhiteSpace(item.MetricKey)) continue;
            var key = item.MetricKey.Trim().ToLowerInvariant();
            if (existing.TryGetValue(key, out var entity))
            {
                entity.HigherIsBetter = item.HigherIsBetter;
                entity.GreenThreshold = Math.Round(item.GreenThreshold, 2);
                entity.YellowThreshold = Math.Round(item.YellowThreshold, 2);
                entity.UpdatedAt = now;
            }
            else
            {
                db.KpiThresholdConfigs.Add(new KpiThresholdConfig
                {
                    TenantId = request.TenantId,
                    MetricKey = key,
                    HigherIsBetter = item.HigherIsBetter,
                    GreenThreshold = Math.Round(item.GreenThreshold, 2),
                    YellowThreshold = Math.Round(item.YellowThreshold, 2),
                    UpdatedAt = now
                });
            }
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("KpiThresholdConfig", request.TenantId.ToString(), "Updated", request.TenantId,
            changes: new { count = request.Items.Count }, ct: ct);

        return await LoadThresholdsAsync(request.TenantId, ct);
    }

    public async Task<WorkingCapitalDto> GetWorkingCapitalAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        var (tenant, period) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var bs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, null, ct);
        var bu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, null, ct);
        var tbLines = await GetActiveTrialBalanceLinesAsync(tenant.Id, period.Id, ct);
        var thresholds = await LoadThresholdsAsync(tenant.Id, ct);
        var periodDays = period.Month > 0 ? DateTime.DaysInMonth(period.Year, period.Month) : 365;

        AgingSummaryDto? recAging = null;
        AgingSummaryDto? payAging = null;
        try
        {
            recAging = await ledgerService.ComputeAgingAsync(tenantId, fiscalPeriodId, "Receivables", null, ct);
            payAging = await ledgerService.ComputeAgingAsync(tenantId, fiscalPeriodId, "Payables", null, ct);
        }
        catch
        {
            // kartice konta možda nisu uvezene
        }

        // Mjesečni trend CCC iz mjesečnih perioda ako postoje
        var trend = new List<WorkingCapitalTrendPointDto>();
        var monthlyPeriods = await db.FiscalPeriods.AsNoTracking()
            .Where(p => p.TenantId == tenant.Id && p.Year == period.Year && p.Month > 0)
            .OrderBy(p => p.Month)
            .ToListAsync(ct);

        foreach (var mp in monthlyPeriods)
        {
            try
            {
                var mBs = await accountingEngine.ComputeStatementAsync(tenantId, mp.Id, StatementType.BalanceSheet, null, ct);
                var mBu = await accountingEngine.ComputeStatementAsync(tenantId, mp.Id, StatementType.IncomeStatement, null, ct);
                var mDays = DateTime.DaysInMonth(mp.Year, mp.Month);
                var mWc = ExecutiveControllingEngine.ComputeWorkingCapital(
                    tenant.Id, tenant.Name, tenant.Currency, mp.DisplayLabel, mDays,
                    mBs, mBu, [], null, null, [], thresholds);
                trend.Add(new WorkingCapitalTrendPointDto(
                    mp.Year, mp.Month, $"{MonthLabels[mp.Month]} {mp.Year}",
                    mWc.DsoDays, mWc.DioDays, mWc.DpoDays, mWc.CccDays, mWc.OperatingWorkingCapital));
            }
            catch
            {
                // period nema bruto bilans
            }
        }

        return ExecutiveControllingEngine.ComputeWorkingCapital(
            tenant.Id, tenant.Name, tenant.Currency, period.DisplayLabel, periodDays,
            bs, bu, tbLines, recAging, payAging, trend, thresholds);
    }

    public async Task<BoardPackDataDto> BuildBoardPackDataAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var kpis = await GetExecutiveKpisAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        var pnl = await GetManagementPnlAsync(tenantId, fiscalPeriodId, "Period", null, ct: ct);
        var waterfall = await GetCostWaterfallAsync(tenantId, fiscalPeriodId, "Period", null, ct);
        var wc = await GetWorkingCapitalAsync(tenantId, fiscalPeriodId, ct);
        var anomalies = await GetRollingAnomaliesAsync(tenantId, fiscalPeriodId, 20m, ct);

        return new BoardPackDataDto(kpis, pnl, waterfall, wc, anomalies, DateTimeOffset.UtcNow);
    }

    // ─── 5D: Profitni i troškovni centri (Dimenzije) & Alokacija zajedničkih troškova ──

    public async Task<IReadOnlyList<ControllingDimensionDto>> ListDimensionsAsync(
        Guid tenantId,
        DimensionType? dimensionType = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var q = db.ControllingDimensions.AsNoTracking().Where(d => d.TenantId == tenantId);
        if (dimensionType.HasValue) q = q.Where(d => d.DimensionType == dimensionType.Value);

        return await q
            .OrderBy(d => d.DimensionType)
            .ThenBy(d => d.Code)
            .Select(d => new ControllingDimensionDto(
                d.Id, d.TenantId, d.DimensionType.ToString(), d.Code, d.Name, d.Headcount, d.IsOverheadCenter, d.IsActive))
            .ToListAsync(ct);
    }

    public async Task<ControllingDimensionDto> UpsertDimensionAsync(UpsertDimensionRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var code = request.Code?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            throw DomainException.Validation("DIMENSION_INVALID", "Šifra i naziv dimenzije su obavezni.");

        var entity = await db.ControllingDimensions
            .FirstOrDefaultAsync(d => d.TenantId == request.TenantId && d.DimensionType == request.DimensionType && d.Code == code, ct);

        if (entity is null)
        {
            entity = new ControllingDimension
            {
                TenantId = request.TenantId,
                DimensionType = request.DimensionType,
                Code = code,
                Name = name,
                Headcount = request.Headcount,
                IsOverheadCenter = request.IsOverheadCenter,
                IsActive = request.IsActive
            };
            db.ControllingDimensions.Add(entity);
        }
        else
        {
            entity.Name = name;
            entity.Headcount = request.Headcount;
            entity.IsOverheadCenter = request.IsOverheadCenter;
            entity.IsActive = request.IsActive;
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("ControllingDimension", entity.Id.ToString(), "Upserted", request.TenantId,
            changes: new { entity.DimensionType, entity.Code, entity.Name, entity.Headcount, entity.IsOverheadCenter }, ct: ct);

        return new ControllingDimensionDto(
            entity.Id, entity.TenantId, entity.DimensionType.ToString(),
            entity.Code, entity.Name, entity.Headcount, entity.IsOverheadCenter, entity.IsActive);
    }

    public async Task DeleteDimensionAsync(Guid dimensionId, CancellationToken ct = default)
    {
        var entity = await db.ControllingDimensions.FirstOrDefaultAsync(d => d.Id == dimensionId, ct)
            ?? throw DomainException.NotFound("DIMENSION_NOT_FOUND", "Dimenzija nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(entity.TenantId, ct))
            throw DomainException.NotFound("DIMENSION_NOT_FOUND", "Dimenzija nije pronađena.");

        db.ControllingDimensions.Remove(entity);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("ControllingDimension", entity.Id.ToString(), "Deleted", entity.TenantId,
            changes: new { entity.Code, entity.Name }, ct: ct);
    }

    public async Task<IReadOnlyList<OverheadAllocationRuleDto>> ListAllocationRulesAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var rules = await db.OverheadAllocationRules.AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        return rules.Select(ToAllocationRuleDto).ToList();
    }

    public async Task<OverheadAllocationRuleDto> UpsertAllocationRuleAsync(UpsertAllocationRuleRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            throw DomainException.Validation("ALLOCATION_RULE_NAME_REQUIRED", "Naziv pravila alokacije je obavezan.");

        OverheadAllocationRule? entity = null;
        if (request.Id.HasValue)
        {
            entity = await db.OverheadAllocationRules.FirstOrDefaultAsync(r => r.Id == request.Id.Value && r.TenantId == request.TenantId, ct);
        }

        var weightsJson = JsonSerializer.Serialize(request.FixedWeights ?? new Dictionary<string, decimal>(), JsonOpts);

        if (entity is null)
        {
            entity = new OverheadAllocationRule
            {
                TenantId = request.TenantId,
                Name = name,
                SourceCostCenter = string.IsNullOrWhiteSpace(request.SourceCostCenter) ? null : request.SourceCostCenter.Trim(),
                SourceAccountPrefixes = string.IsNullOrWhiteSpace(request.SourceAccountPrefixes) ? null : request.SourceAccountPrefixes.Trim(),
                Method = request.Method,
                FixedWeightsJson = weightsJson,
                IsActive = request.IsActive
            };
            db.OverheadAllocationRules.Add(entity);
        }
        else
        {
            entity.Name = name;
            entity.SourceCostCenter = string.IsNullOrWhiteSpace(request.SourceCostCenter) ? null : request.SourceCostCenter.Trim();
            entity.SourceAccountPrefixes = string.IsNullOrWhiteSpace(request.SourceAccountPrefixes) ? null : request.SourceAccountPrefixes.Trim();
            entity.Method = request.Method;
            entity.FixedWeightsJson = weightsJson;
            entity.IsActive = request.IsActive;
        }

        await db.SaveChangesAsync(ct);
        await audit.LogAsync("OverheadAllocationRule", entity.Id.ToString(), "Upserted", request.TenantId,
            changes: new { entity.Name, entity.Method, entity.SourceCostCenter }, ct: ct);

        return ToAllocationRuleDto(entity);
    }

    public async Task DeleteAllocationRuleAsync(Guid ruleId, CancellationToken ct = default)
    {
        var entity = await db.OverheadAllocationRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct)
            ?? throw DomainException.NotFound("ALLOCATION_RULE_NOT_FOUND", "Pravilo alokacije nije pronađeno.");

        if (!await tenantScope.CanAccessTenantAsync(entity.TenantId, ct))
            throw DomainException.NotFound("ALLOCATION_RULE_NOT_FOUND", "Pravilo alokacije nije pronađeno.");

        db.OverheadAllocationRules.Remove(entity);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("OverheadAllocationRule", entity.Id.ToString(), "Deleted", entity.TenantId,
            changes: new { entity.Name }, ct: ct);
    }

    public async Task<DimensionPnlMatrixDto> GetPnlByDimensionAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        DimensionType dimensionType = DimensionType.ProfitCenter,
        bool applyOverheadAllocation = true,
        int? month = null,
        CancellationToken ct = default)
    {
        var (tenant, period) = await ResolveTenantAndPeriodAsync(tenantId, fiscalPeriodId, ct);
        var pnlRules = await LoadPnlRulesAsync(tenant.Id, tenant.Jurisdiction, ct);

        var periodIds = await db.FiscalPeriods.AsNoTracking()
            .Where(p => p.TenantId == tenant.Id && p.Year == period.Year)
            .Select(p => p.Id)
            .ToListAsync(ct);

        var query = db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenant.Id && (e.FiscalPeriodId == period.Id || periodIds.Contains(e.FiscalPeriodId)));

        var effectiveMonth = month ?? (period.Month > 0 ? (int?)period.Month : null);
        if (effectiveMonth.HasValue)
        {
            var start = new DateOnly(period.Year, effectiveMonth.Value, 1);
            var end = start.AddMonths(1).AddDays(-1);
            query = query.Where(e => e.PostingDate >= start && e.PostingDate <= end);
        }

        var entries = await query.ToListAsync(ct);
        var dims = await db.ControllingDimensions.AsNoTracking()
            .Where(d => d.TenantId == tenant.Id)
            .ToListAsync(ct);
        var allocRules = await db.OverheadAllocationRules.AsNoTracking()
            .Where(r => r.TenantId == tenant.Id && r.IsActive)
            .ToListAsync(ct);

        var label = effectiveMonth.HasValue ? $"{MonthLabels[effectiveMonth.Value]} {period.Year}" : period.DisplayLabel;
        return DimensionControllingEngine.ComputeMatrix(
            tenant.Id, tenant.Name, tenant.Currency, label,
            dimensionType, entries, dims, allocRules, pnlRules, applyOverheadAllocation);
    }

    // ─── Interni helperi (dijeli i BudgetAndForecastService) ──────────────────────────

    internal async Task<IReadOnlyList<PnlRuleDefinition>> LoadPnlRulesAsync(Guid tenantId, Jurisdiction jurisdiction, CancellationToken ct)
    {
        var custom = await db.ManagementPnlRules.AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.AccountPrefix)
            .ToListAsync(ct);

        if (custom.Count > 0)
            return custom.Select(r => new PnlRuleDefinition(r.CategoryCode, r.CategoryLabel, r.AccountPrefix, r.SortOrder)).ToList();

        return ManagementPnlEngine.GetDefaultRules(jurisdiction);
    }

    internal sealed record MonthlyFlowsStore(
        string DataSource,
        Dictionary<(int Year, int Month), IReadOnlyList<AccountFlowItem>> ByYearMonth);

    /// <summary>
    /// Učitava mjesečne promete za [targetYear - 1 .. targetYear]:
    /// primarno iz glavne knjige (LedgerEntry po PostingDate), uz automatski fallback na mjesečne bruto bilanse.
    /// </summary>
    internal async Task<MonthlyFlowsStore> LoadMonthlyAccountFlowsAsync(Guid tenantId, int targetYear, CancellationToken ct)
    {
        var minYear = targetYear - 1;
        var startDate = new DateOnly(minYear, 1, 1);
        var endDate = new DateOnly(targetYear, 12, 31);

        var map = new Dictionary<(int Year, int Month), IReadOnlyList<AccountFlowItem>>();
        var usedLedger = false;

        // 1. Primarni izvor: glavna knjiga po PostingDate
        var glRows = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.PostingDate >= startDate && e.PostingDate <= endDate)
            .GroupBy(e => new { e.PostingDate.Year, e.PostingDate.Month, e.AccountCode })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                g.Key.AccountCode,
                Debit = g.Sum(x => x.Debit),
                Credit = g.Sum(x => x.Credit)
            })
            .ToListAsync(ct);

        if (glRows.Count > 0)
        {
            usedLedger = true;
            foreach (var grp in glRows.GroupBy(r => (r.Year, r.Month)))
            {
                map[grp.Key] = grp
                    .Select(x => new AccountFlowItem(x.AccountCode, x.AccountCode, Math.Round(x.Debit, 2), Math.Round(x.Credit, 2)))
                    .ToList();
            }
        }

        // 2. Fallback na mjesečne bruto bilanse za mjesece koji nemaju GL podatke
        var monthlyPeriods = await db.FiscalPeriods.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.Year >= minYear && p.Year <= targetYear && p.Month > 0)
            .ToListAsync(ct);

        if (monthlyPeriods.Count > 0)
        {
            var periodIds = monthlyPeriods.Select(p => p.Id).ToList();
            var imports = await db.TrialBalanceImports.AsNoTracking()
                .Include(i => i.Lines)
                .Where(i => i.TenantId == tenantId && i.IsActiveVersion && periodIds.Contains(i.FiscalPeriodId))
                .ToListAsync(ct);

            var periodMap = monthlyPeriods.ToDictionary(p => p.Id);
            foreach (var imp in imports)
            {
                if (!periodMap.TryGetValue(imp.FiscalPeriodId, out var fp) || fp.Month <= 0) continue;
                var key = (fp.Year, fp.Month);
                if (!map.ContainsKey(key) && imp.Lines.Count > 0)
                {
                    // Ako je mjesečni TB uvezen sa tekućim prometom, koristi PeriodDebit/PeriodCredit, inače CloseDebit/CloseCredit
                    var hasPeriodFlow = imp.Lines.Any(l => l.PeriodDebit != 0m || l.PeriodCredit != 0m);
                    map[key] = imp.Lines
                        .Select(l => new AccountFlowItem(
                            l.AccountCode, l.AccountName,
                            hasPeriodFlow ? l.PeriodDebit : l.CloseDebit,
                            hasPeriodFlow ? l.PeriodCredit : l.CloseCredit))
                        .ToList();
                }
            }
        }

        return new MonthlyFlowsStore(usedLedger ? "Ledger" : "TrialBalance", map);
    }

    internal async Task<IReadOnlyList<TrialBalanceLine>> GetActiveTrialBalanceLinesAsync(Guid tenantId, Guid fiscalPeriodId, CancellationToken ct)
    {
        var imp = await db.TrialBalanceImports.AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion, ct);
        return imp?.Lines.ToList() ?? [];
    }

    private async Task<(Tenant Tenant, FiscalPeriod Period)> ResolveTenantAndPeriodAsync(Guid tenantId, Guid fiscalPeriodId, CancellationToken ct)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        return (tenant, period);
    }

    private async Task<Tenant> ResolveTenantAndYearGuardAsync(Guid tenantId, int year, CancellationToken ct)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && year != allowedYear.Value)
            throw DomainException.Forbidden("AUDITOR_YEAR_RESTRICTED", $"Revizorski pristup je ograničen na fiskalnu godinu {allowedYear.Value}.");

        return await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");
    }

    private async Task<FiscalPeriod?> FindPreviousComparablePeriodAsync(Guid tenantId, FiscalPeriod period, CancellationToken ct)
    {
        if (period.Month > 0)
        {
            var (py, pm) = period.Month == 1 ? (period.Year - 1, 12) : (period.Year, period.Month - 1);
            return await db.FiscalPeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Year == py && p.Month == pm, ct);
        }

        return await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Year == period.Year - 1 && p.Month == 0, ct);
    }

    private async Task<IReadOnlyList<KpiThresholdDto>> LoadThresholdsAsync(Guid tenantId, CancellationToken ct)
    {
        var defaults = ExecutiveControllingEngine.GetDefaultThresholds();
        var overrides = await db.KpiThresholdConfigs.AsNoTracking()
            .Where(k => k.TenantId == tenantId)
            .ToDictionaryAsync(k => k.MetricKey, StringComparer.OrdinalIgnoreCase, ct);

        return defaults.Select(d =>
            overrides.TryGetValue(d.MetricKey, out var ov)
                ? d with { HigherIsBetter = ov.HigherIsBetter, GreenThreshold = ov.GreenThreshold, YellowThreshold = ov.YellowThreshold }
                : d).ToList();
    }

    private async Task<List<LedgerEntry>> QueryFilteredLedgerEntriesAsync(
        Guid tenantId, int year, int? month, string mode,
        string? profitCenter, string? costCenter, string? projectCode, CancellationToken ct)
    {
        var q = db.LedgerEntries.AsNoTracking().Where(e => e.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(profitCenter)) q = q.Where(e => e.ProfitCenter == profitCenter.Trim());
        if (!string.IsNullOrWhiteSpace(costCenter)) q = q.Where(e => e.CostCenter == costCenter.Trim());
        if (!string.IsNullOrWhiteSpace(projectCode)) q = q.Where(e => e.ProjectCode == projectCode.Trim());

        if (mode == "YTD" && month.HasValue)
        {
            var s = new DateOnly(year, 1, 1);
            var eDate = new DateOnly(year, month.Value, DateTime.DaysInMonth(year, month.Value));
            q = q.Where(e => e.PostingDate >= s && e.PostingDate <= eDate);
        }
        else if (month.HasValue)
        {
            var s = new DateOnly(year, month.Value, 1);
            var eDate = s.AddMonths(1).AddDays(-1);
            q = q.Where(e => e.PostingDate >= s && e.PostingDate <= eDate);
        }
        else
        {
            var s = new DateOnly(year, 1, 1);
            var eDate = new DateOnly(year, 12, 31);
            q = q.Where(e => e.PostingDate >= s && e.PostingDate <= eDate);
        }

        return await q.ToListAsync(ct);
    }

    private static string NormalizeMode(string? mode) => (mode ?? "Period").Trim().ToUpperInvariant() switch
    {
        "MOM" => "MoM",
        "YOY" => "YoY",
        "YTD" => "YTD",
        "LTM" => "LTM",
        _ => "Period"
    };

    private static int ResolveLatestAvailableMonth(MonthlyFlowsStore store, int year)
    {
        var monthsInYear = store.ByYearMonth.Keys.Where(k => k.Year == year).Select(k => k.Month).ToList();
        return monthsInYear.Count > 0 ? monthsInYear.Max() : 12;
    }

    private static IReadOnlyList<AccountFlowItem> GetMonthFlows(MonthlyFlowsStore store, int year, int month) =>
        store.ByYearMonth.TryGetValue((year, month), out var list) ? list : [];

    private static IReadOnlyList<AccountFlowItem> MergeMonthRangeFlows(MonthlyFlowsStore store, int year, int fromMonth, int toMonth)
    {
        var months = Enumerable.Range(fromMonth, Math.Max(0, toMonth - fromMonth + 1)).Select(m => (year, m)).ToList();
        return MergeExplicitMonths(store, months);
    }

    private static List<(int Year, int Month)> BuildTrailing12Months(int endYear, int endMonth)
    {
        var list = new List<(int, int)>(12);
        var anchor = new DateOnly(endYear, endMonth, 1);
        for (var i = 11; i >= 0; i--)
        {
            var d = anchor.AddMonths(-i);
            list.Add((d.Year, d.Month));
        }
        return list;
    }

    private static IReadOnlyList<AccountFlowItem> MergeExplicitMonths(MonthlyFlowsStore store, IReadOnlyList<(int Year, int Month)> months)
    {
        var combined = new Dictionary<string, (string Name, decimal D, decimal C)>(StringComparer.OrdinalIgnoreCase);
        foreach (var ym in months)
        {
            if (!store.ByYearMonth.TryGetValue(ym, out var items)) continue;
            foreach (var it in items)
            {
                if (combined.TryGetValue(it.AccountCode, out var cur))
                    combined[it.AccountCode] = (cur.Name, Math.Round(cur.D + it.Debit, 2), Math.Round(cur.C + it.Credit, 2));
                else
                    combined[it.AccountCode] = (it.AccountName, it.Debit, it.Credit);
            }
        }
        return combined.Select(kv => new AccountFlowItem(kv.Key, kv.Value.Name, kv.Value.D, kv.Value.C)).ToList();
    }

    private static OverheadAllocationRuleDto ToAllocationRuleDto(OverheadAllocationRule r)
    {
        Dictionary<string, decimal> weights;
        try
        {
            weights = JsonSerializer.Deserialize<Dictionary<string, decimal>>(r.FixedWeightsJson) ?? [];
        }
        catch
        {
            weights = [];
        }
        return new OverheadAllocationRuleDto(
            r.Id, r.TenantId, r.Name, r.SourceCostCenter, r.SourceAccountPrefixes,
            r.Method.ToString(), weights, r.IsActive);
    }
}
