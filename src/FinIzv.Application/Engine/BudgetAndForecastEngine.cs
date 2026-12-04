using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record VarianceLineDto(
    string Code,
    string Label,
    string TargetType, // "PnlCategory" | "AccountPrefix" | "Subtotal"
    decimal Actual,
    decimal Budget,
    decimal VarianceAmount,
    decimal? VariancePct,
    bool? IsFavorable,
    bool IsSubtotal,
    bool IsExpense);

public sealed record VarianceAnalysisDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    int FiscalYear,
    Guid BudgetVersionId,
    string BudgetName,
    string Scope, // "Month" | "YTD" | "FullYear"
    int? Month,
    decimal ActualRevenue,
    decimal BudgetRevenue,
    decimal ActualEbitda,
    decimal BudgetEbitda,
    decimal ActualNetProfit,
    decimal BudgetNetProfit,
    IReadOnlyList<VarianceLineDto> Lines);

public sealed record ReforecastMonthDto(
    int Month,
    string Label,
    string Source, // "Actual" | "Forecast"
    decimal Revenue,
    decimal Cogs,
    decimal TotalOpex,
    decimal Ebitda,
    decimal NetProfit,
    decimal BudgetRevenue,
    decimal BudgetEbitda,
    decimal BudgetNetProfit);

public sealed record RollingForecastDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    int FiscalYear,
    int ActualThroughMonth,
    Guid? BudgetVersionId,
    string? BudgetName,
    decimal YtdActualRevenue,
    decimal RemainingForecastRevenue,
    decimal FullYearReforecastRevenue,
    decimal FullYearBudgetRevenue,
    decimal? PriorYearRevenue,
    decimal FullYearReforecastEbitda,
    decimal FullYearBudgetEbitda,
    decimal? PriorYearEbitda,
    decimal FullYearReforecastNetProfit,
    decimal FullYearBudgetNetProfit,
    decimal? PriorYearNetProfit,
    IReadOnlyList<ReforecastMonthDto> Months);

public sealed record WhatIfParametersDto(
    decimal RevenueDeltaPct = 0m,
    decimal CogsDeltaPct = 0m,
    decimal PayrollDeltaPct = 0m,
    decimal OtherOpexDeltaPct = 0m,
    decimal DsoDeltaDays = 0m,
    decimal DpoDeltaDays = 0m,
    decimal DioDeltaDays = 0m,
    decimal TaxRatePct = 10m);

public sealed record WhatIfMetricComparisonDto(
    string Key,
    string Label,
    decimal Baseline,
    decimal Simulated,
    decimal Delta,
    decimal? DeltaPct,
    string Unit);

public sealed record WhatIfSimulationResultDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    WhatIfParametersDto Parameters,
    decimal BaselineRevenue,
    decimal SimulatedRevenue,
    decimal BaselineGrossProfit,
    decimal SimulatedGrossProfit,
    decimal BaselineEbitda,
    decimal SimulatedEbitda,
    decimal BaselineEbit,
    decimal SimulatedEbit,
    decimal BaselineNetProfit,
    decimal SimulatedNetProfit,
    decimal WorkingCapitalCashImpact,
    decimal OperatingCashImpact,
    decimal BaselineCash,
    decimal SimulatedEndingCash,
    IReadOnlyList<WhatIfMetricComparisonDto> Comparisons);

/// <summary>
/// Deterministički engine za raspodjelu budžeta, Plan vs. Ostvarenje (Variance), Rolling Forecast (YTD + Plan) i What-If simulacije.
/// </summary>
public static class BudgetAndForecastEngine
{
    private static readonly string[] MonthNames =
        ["", "Jan", "Feb", "Mar", "Apr", "Maj", "Jun", "Jul", "Avg", "Sep", "Okt", "Nov", "Dec"];

    /// <summary>
    /// Raspoređuje godišnji iznos budžeta na 12 mjeseci (ravnomjerno ili po sezonalnosti) bez greške zaokruživanja.
    /// </summary>
    public static decimal[] DistributeAnnualAmount(decimal annualAmount, decimal[]? seasonalWeights = null)
    {
        var months = new decimal[12];
        var total = Math.Round(annualAmount, 2);

        decimal[] weights;
        if (seasonalWeights is { Length: 12 } && seasonalWeights.Sum(w => Math.Abs(w)) > 0m)
        {
            weights = seasonalWeights.Select(Math.Abs).ToArray();
        }
        else
        {
            weights = Enumerable.Repeat(1m, 12).ToArray();
        }

        var wSum = weights.Sum();
        decimal allocated = 0m;
        for (var i = 0; i < 11; i++)
        {
            var val = Math.Round(total * (weights[i] / wSum), 2);
            months[i] = val;
            allocated += val;
        }
        months[11] = Math.Round(total - allocated, 2);
        return months;
    }

    public static VarianceAnalysisDto ComputeVariance(
        Guid tenantId,
        string tenantName,
        string currency,
        int fiscalYear,
        BudgetVersion budget,
        string scope,
        int? month,
        IReadOnlyList<AccountFlowItem> actualFlows,
        IReadOnlyList<PnlRuleDefinition> rules)
    {
        var actualCat = ManagementPnlEngine.AggregateCategories(actualFlows, rules);

        // Odredi koje mjesece sabiramo za budžet
        var monthsRange = scope switch
        {
            "Month" when month is >= 1 and <= 12 => new[] { month.Value },
            "YTD" when month is >= 1 and <= 12 => Enumerable.Range(1, month.Value).ToArray(),
            _ => Enumerable.Range(1, 12).ToArray()
        };

        var budgetCat = ManagementPnlEngine.CategoryMetadata
            .ToDictionary(c => c.Code, _ => 0m, StringComparer.OrdinalIgnoreCase);

        var accountPrefixLines = new List<VarianceLineDto>();

        foreach (var bl in budget.Lines)
        {
            var plannedAmt = Math.Round(monthsRange.Sum(m => bl.GetMonth(m)), 2);

            if (bl.TargetType == BudgetTargetType.PnlCategory)
            {
                var catKey = bl.TargetCode.Trim().ToUpperInvariant();
                if (budgetCat.ContainsKey(catKey))
                    budgetCat[catKey] = Math.Round(budgetCat[catKey] + plannedAmt, 2);
            }
            else
            {
                // Sintetički konto: mapiraj ga i u P&L kategoriju za zbirni prikaz + zadrži detaljnu liniju
                var prefix = bl.TargetCode.Trim();
                var matchedCat = ManagementPnlEngine.MatchCategory(prefix, rules);
                if (matchedCat is not null && budgetCat.ContainsKey(matchedCat))
                    budgetCat[matchedCat] = Math.Round(budgetCat[matchedCat] + plannedAmt, 2);

                var isExp = matchedCat is not null &&
                            ManagementPnlEngine.CategoryMetadata.FirstOrDefault(c => c.Code == matchedCat).IsExpense;

                var actualPrefixAmt = Math.Round(actualFlows
                    .Where(f => f.AccountCode.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Sum(f => isExp ? f.Debit - f.Credit : f.Credit - f.Debit), 2);

                accountPrefixLines.Add(MakeVarianceLine(
                    prefix,
                    string.IsNullOrWhiteSpace(bl.TargetLabel) ? $"Konto {prefix}*" : bl.TargetLabel,
                    "AccountPrefix", actualPrefixAmt, plannedAmt, false, isExp));
            }
        }

        var actualPnl = ManagementPnlEngine.BuildResultFromTotals(
            tenantId, tenantName, currency, $"{fiscalYear}", scope, "Actual", null, actualCat, null, rules);
        var budgetPnl = ManagementPnlEngine.BuildResultFromTotals(
            tenantId, tenantName, currency, $"{fiscalYear}", scope, "Budget", null, budgetCat, null, rules);

        var lines = new List<VarianceLineDto>();
        for (var i = 0; i < actualPnl.Lines.Count; i++)
        {
            var a = actualPnl.Lines[i];
            var b = budgetPnl.Lines[i];
            lines.Add(MakeVarianceLine(
                a.Code, a.Label, a.IsSubtotal ? "Subtotal" : "PnlCategory",
                a.Amount, b.Amount, a.IsSubtotal, a.IsExpense));
        }

        // Dodaj specifične budžetske stavke po sintetičkim kontima na kraj (ako ih korisnik koristi)
        if (accountPrefixLines.Count > 0)
            lines.AddRange(accountPrefixLines);

        return new VarianceAnalysisDto(
            tenantId, tenantName, currency, fiscalYear,
            budget.Id, budget.Name, scope, month,
            actualPnl.Revenue, budgetPnl.Revenue,
            actualPnl.Ebitda, budgetPnl.Ebitda,
            actualPnl.NetProfit, budgetPnl.NetProfit,
            lines);
    }

    public static RollingForecastDto ComputeRollingForecast(
        Guid tenantId,
        string tenantName,
        string currency,
        int fiscalYear,
        int actualThroughMonth,
        BudgetVersion? budget,
        IReadOnlyDictionary<int, Dictionary<string, decimal>> actualMonthlyCategories,
        Dictionary<string, decimal>? priorYearCategories,
        IReadOnlyList<PnlRuleDefinition> rules)
    {
        var cutoff = Math.Clamp(actualThroughMonth, 0, 12);
        var months = new List<ReforecastMonthDto>(12);

        decimal ytdRev = 0m, remRev = 0m, fyBudRev = 0m;
        decimal fyRefEbitda = 0m, fyBudEbitda = 0m;
        decimal fyRefNet = 0m, fyBudNet = 0m;

        for (var m = 1; m <= 12; m++)
        {
            var budCats = AggregateBudgetForMonth(budget, m, rules);
            var budPnl = ManagementPnlEngine.BuildResultFromTotals(
                tenantId, tenantName, currency, $"{MonthNames[m]} {fiscalYear}", "Month", "Budget", null, budCats, null, rules);

            bool hasActual = m <= cutoff && actualMonthlyCategories.TryGetValue(m, out var actCats);
            ManagementPnlResultDto activePnl;
            string source;

            if (hasActual)
            {
                activePnl = ManagementPnlEngine.BuildResultFromTotals(
                    tenantId, tenantName, currency, $"{MonthNames[m]} {fiscalYear}", "Month", "Actual", null, actualMonthlyCategories[m], null, rules);
                source = "Actual";
                ytdRev += activePnl.Revenue;
            }
            else
            {
                activePnl = budPnl;
                source = "Forecast";
                remRev += activePnl.Revenue;
            }

            fyBudRev += budPnl.Revenue;
            fyRefEbitda += activePnl.Ebitda;
            fyBudEbitda += budPnl.Ebitda;
            fyRefNet += activePnl.NetProfit;
            fyBudNet += budPnl.NetProfit;

            months.Add(new ReforecastMonthDto(
                m, $"{MonthNames[m]} {fiscalYear}", source,
                activePnl.Revenue, activePnl.Cogs, activePnl.TotalOpex,
                activePnl.Ebitda, activePnl.NetProfit,
                budPnl.Revenue, budPnl.Ebitda, budPnl.NetProfit));
        }

        decimal? priorRev = null, priorEbitda = null, priorNet = null;
        if (priorYearCategories is not null)
        {
            var py = ManagementPnlEngine.BuildResultFromTotals(
                tenantId, tenantName, currency, $"{fiscalYear - 1}", "FullYear", "PriorYear", null, priorYearCategories, null, rules);
            priorRev = py.Revenue;
            priorEbitda = py.Ebitda;
            priorNet = py.NetProfit;
        }

        return new RollingForecastDto(
            tenantId, tenantName, currency, fiscalYear, cutoff,
            budget?.Id, budget?.Name,
            Math.Round(ytdRev, 2),
            Math.Round(remRev, 2),
            Math.Round(ytdRev + remRev, 2),
            Math.Round(fyBudRev, 2),
            priorRev,
            Math.Round(fyRefEbitda, 2),
            Math.Round(fyBudEbitda, 2),
            priorEbitda,
            Math.Round(fyRefNet, 2),
            Math.Round(fyBudNet, 2),
            priorNet,
            months);
    }

    public static WhatIfSimulationResultDto SimulateWhatIf(
        ManagementPnlResultDto basePnl,
        decimal baselineCash,
        int periodDays,
        WhatIfParametersDto p)
    {
        var days = Math.Max(30, periodDays);
        decimal LineAmt(string code) => basePnl.Lines.FirstOrDefault(l => l.Code == code)?.Amount ?? 0m;

        var baseRev = basePnl.Revenue;
        var baseCogs = basePnl.Cogs;
        var basePayroll = LineAmt(ManagementPnlEngine.CatOpexPayroll);
        var baseOtherOpex = Math.Round(basePnl.TotalOpex - basePayroll, 2);
        var baseDepr = basePnl.Depreciation;
        var baseFinOther = Math.Round(LineAmt("FIN_NET") + LineAmt("OTHER_NET"), 2);

        var simRev = Math.Round(baseRev * (1m + p.RevenueDeltaPct / 100m), 2);
        // COGS prati promjenu obima prihoda + dodatnu promjenu nabavne cijene
        var simCogs = Math.Round(baseCogs * (1m + p.RevenueDeltaPct / 100m) * (1m + p.CogsDeltaPct / 100m), 2);
        var simGross = Math.Round(simRev - simCogs, 2);

        var simPayroll = Math.Round(basePayroll * (1m + p.PayrollDeltaPct / 100m), 2);
        var simOtherOpex = Math.Round(baseOtherOpex * (1m + p.OtherOpexDeltaPct / 100m), 2);
        var simTotalOpex = Math.Round(simPayroll + simOtherOpex, 2);

        var simEbitda = Math.Round(simGross - simTotalOpex, 2);
        var simEbit = Math.Round(simEbitda - baseDepr, 2);
        var simEbt = Math.Round(simEbit + baseFinOther, 2);

        var taxRate = Math.Clamp(p.TaxRatePct, 0m, 50m) / 100m;
        var simTax = simEbt > 0m ? Math.Round(simEbt * taxRate, 2) : 0m;
        var simNet = Math.Round(simEbt - simTax, 2);

        // Uticaj promjene DSO / DPO / DIO na gotovinu (povećanje DSO/DIO troši keš; povećanje DPO oslobađa keš)
        var dailyRev = simRev / days;
        var dailyCost = (simCogs > 0m ? simCogs : simTotalOpex) / days;
        var dsoCash = Math.Round(-p.DsoDeltaDays * dailyRev, 2);
        var dioCash = Math.Round(-p.DioDeltaDays * dailyCost, 2);
        var dpoCash = Math.Round(p.DpoDeltaDays * dailyCost, 2);
        var wcCashImpact = Math.Round(dsoCash + dioCash + dpoCash, 2);

        var ebitdaDelta = Math.Round(simEbitda - basePnl.Ebitda, 2);
        var baseTax = LineAmt(ManagementPnlEngine.CatTax);
        var taxDelta = Math.Round(simTax - baseTax, 2);
        var operatingCashImpact = Math.Round(ebitdaDelta - taxDelta + wcCashImpact, 2);
        var simEndingCash = Math.Round(baselineCash + operatingCashImpact, 2);

        static WhatIfMetricComparisonDto Cmp(string key, string label, decimal b, decimal s, string unit)
        {
            var d = Math.Round(s - b, 2);
            var pct = b != 0m ? Math.Round(d / Math.Abs(b) * 100m, 1) : (decimal?)null;
            return new(key, label, b, s, d, pct, unit);
        }

        var comparisons = new List<WhatIfMetricComparisonDto>
        {
            Cmp("revenue", "Poslovni prihodi", baseRev, simRev, "currency"),
            Cmp("gross_profit", "Bruto dobit", basePnl.GrossProfit, simGross, "currency"),
            Cmp("ebitda", "EBITDA", basePnl.Ebitda, simEbitda, "currency"),
            Cmp("ebit", "EBIT", basePnl.Ebit, simEbit, "currency"),
            Cmp("net_profit", "Neto dobit", basePnl.NetProfit, simNet, "currency"),
            Cmp("ending_cash", "Projekcija stanja gotovine", baselineCash, simEndingCash, "currency")
        };

        return new WhatIfSimulationResultDto(
            basePnl.TenantId, basePnl.TenantName, basePnl.Currency, basePnl.PeriodLabel, p,
            baseRev, simRev,
            basePnl.GrossProfit, simGross,
            basePnl.Ebitda, simEbitda,
            basePnl.Ebit, simEbit,
            basePnl.NetProfit, simNet,
            wcCashImpact, operatingCashImpact,
            baselineCash, simEndingCash,
            comparisons);
    }

    private static Dictionary<string, decimal> AggregateBudgetForMonth(
        BudgetVersion? budget, int month, IReadOnlyList<PnlRuleDefinition> rules)
    {
        var map = ManagementPnlEngine.CategoryMetadata
            .ToDictionary(c => c.Code, _ => 0m, StringComparer.OrdinalIgnoreCase);

        if (budget is null) return map;

        foreach (var bl in budget.Lines)
        {
            var val = bl.GetMonth(month);
            if (val == 0m) continue;

            if (bl.TargetType == BudgetTargetType.PnlCategory)
            {
                var k = bl.TargetCode.Trim().ToUpperInvariant();
                if (map.ContainsKey(k))
                    map[k] = Math.Round(map[k] + val, 2);
            }
            else
            {
                var cat = ManagementPnlEngine.MatchCategory(bl.TargetCode, rules);
                if (cat is not null && map.ContainsKey(cat))
                    map[cat] = Math.Round(map[cat] + val, 2);
            }
        }
        return map;
    }

    private static VarianceLineDto MakeVarianceLine(
        string code, string label, string targetType,
        decimal actual, decimal budget, bool isSubtotal, bool isExpense)
    {
        var diff = Math.Round(actual - budget, 2);
        var pct = budget != 0m ? Math.Round(diff / Math.Abs(budget) * 100m, 1) : (decimal?)null;
        bool? fav = diff != 0m ? (isExpense ? diff < 0m : diff > 0m) : null;
        return new VarianceLineDto(code, label, targetType, actual, budget, diff, pct, fav, isSubtotal, isExpense);
    }
}
