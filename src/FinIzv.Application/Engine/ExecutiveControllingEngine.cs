using FinIzv.Application.Services;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record KpiThresholdDto(
    string MetricKey,
    string Label,
    string Category,
    string Unit, // "ratio" | "currency" | "percent" | "days"
    bool HigherIsBetter,
    decimal GreenThreshold,
    decimal YellowThreshold);

public sealed record ExecutiveKpiCardDto(
    string Key,
    string Label,
    string Category, // "Likvidnost" | "Zaduženost" | "Profitabilnost" | "Obrtni kapital"
    decimal? CurrentValue,
    decimal? PreviousValue,
    decimal? ChangePct,
    string Unit,
    string TrafficLight, // "good" | "warn" | "bad" | "neutral"
    string Formula,
    decimal? GreenThreshold,
    decimal? YellowThreshold);

public sealed record ExecutiveKpiDashboardDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    string? ComparePeriodLabel,
    bool UsedLtmForDebtRatio,
    decimal CurrentAssets,
    decimal Inventory,
    decimal Cash,
    decimal Receivables,
    decimal ShortTermLiabilities,
    decimal LongTermLiabilities,
    decimal TotalEquity,
    decimal TotalAssets,
    decimal NetDebt,
    decimal NetWorkingCapital,
    decimal AnnualizedOrLtmEbitda,
    IReadOnlyList<ExecutiveKpiCardDto> Cards);

public sealed record WorkingCapitalTrendPointDto(
    int Year,
    int Month,
    string Label,
    decimal? DsoDays,
    decimal? DioDays,
    decimal? DpoDays,
    decimal? CccDays,
    decimal OperatingWorkingCapital);

public sealed record WorkingCapitalDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    int PeriodDays,
    decimal Receivables,
    decimal Inventory,
    decimal Payables,
    decimal Cash,
    decimal CurrentAssets,
    decimal ShortTermLiabilities,
    decimal NetWorkingCapital,
    decimal OperatingWorkingCapital,
    decimal? OwcPercentOfRevenue,
    decimal? DsoDays,
    decimal? DioDays,
    decimal? DpoDays,
    decimal? CccDays,
    string CccStatus, // "good" | "warn" | "bad" | "neutral"
    AgingSummaryDto? ReceivablesAging,
    AgingSummaryDto? PayablesAging,
    IReadOnlyList<WorkingCapitalTrendPointDto> MonthlyTrend);

public sealed record EnhancedAnomalyDto(
    string AnomalyKey,
    string Severity, // "high" | "medium" | "low"
    string Category,
    string? AccountCode,
    string Title,
    string Explanation,
    decimal? CurrentAmount,
    decimal? BaselineAmount,
    decimal? DeviationPct,
    string ReviewStatus, // "Open" | "Reviewed" | "Dismissed"
    string? ReviewComment,
    DateTimeOffset? ReviewedAt);

/// <summary>
/// Deterministički engine za Executive KPI semafore, Obrtni kapital (DSO/DIO/DPO/CCC/NWC) i rolling anomalije.
/// </summary>
public static class ExecutiveControllingEngine
{
    public static IReadOnlyList<KpiThresholdDto> GetDefaultThresholds() =>
    [
        new("current_ratio", "Tekuća likvidnost (Current Ratio)", "Likvidnost", "ratio", true, 1.50m, 1.00m),
        new("quick_ratio", "Ubrzana likvidnost (Quick Ratio)", "Likvidnost", "ratio", true, 1.00m, 0.70m),
        new("nwc", "Neto obrtni kapital (NWC)", "Likvidnost", "currency", true, 0.01m, -10000m),
        new("net_debt_to_ebitda", "Neto dug / EBITDA", "Zaduženost", "ratio", false, 2.50m, 4.00m),
        new("debt_to_equity", "Dug / Kapital (Debt-to-Equity)", "Zaduženost", "ratio", false, 1.50m, 2.50m),
        new("roe", "Povrat na kapital (ROE)", "Profitabilnost", "percent", true, 15.0m, 5.0m),
        new("roa", "Povrat na imovinu (ROA)", "Profitabilnost", "percent", true, 8.0m, 2.0m),
        new("ebitda_margin", "EBITDA marža", "Profitabilnost", "percent", true, 15.0m, 5.0m),
        new("net_margin", "Neto marža", "Profitabilnost", "percent", true, 8.0m, 2.0m),
        new("ccc_days", "Ciklus konverzije gotovine (CCC)", "Obrtni kapital", "days", false, 45.0m, 75.0m),
        new("dso_days", "Dani naplate kupaca (DSO)", "Obrtni kapital", "days", false, 45.0m, 75.0m)
    ];

    public static string EvaluateTrafficLight(decimal? value, KpiThresholdDto? threshold)
    {
        if (!value.HasValue || threshold is null) return "neutral";
        var v = value.Value;
        if (threshold.HigherIsBetter)
        {
            if (v >= threshold.GreenThreshold) return "good";
            if (v >= threshold.YellowThreshold) return "warn";
            return "bad";
        }
        else
        {
            if (v <= threshold.GreenThreshold) return "good";
            if (v <= threshold.YellowThreshold) return "warn";
            return "bad";
        }
    }

    public static ExecutiveKpiDashboardDto ComputeExecutiveKpis(
        Guid tenantId,
        string tenantName,
        string currency,
        string periodLabel,
        string? compareLabel,
        FinancialStatementResult bs,
        FinancialStatementResult bu,
        FinancialStatementResult? prevBs,
        FinancialStatementResult? prevBu,
        IReadOnlyList<TrialBalanceLine> currentTbLines,
        decimal? ltmEbitda,
        int periodDays,
        IReadOnlyList<KpiThresholdDto> thresholds)
    {
        var cur = ExtractBalanceMetrics(bs, bu, currentTbLines, ltmEbitda, periodDays);
        var prev = prevBs is not null && prevBu is not null
            ? ExtractBalanceMetrics(prevBs, prevBu, [], null, periodDays)
            : null;

        var thMap = thresholds.ToDictionary(t => t.MetricKey, StringComparer.OrdinalIgnoreCase);

        static decimal? PctChange(decimal? c, decimal? p) =>
            c.HasValue && p.HasValue && p.Value != 0m
                ? Math.Round((c.Value - p.Value) / Math.Abs(p.Value) * 100m, 1)
                : null;

        ExecutiveKpiCardDto Card(string key, string label, string category, decimal? cVal, decimal? pVal, string unit, string formula)
        {
            thMap.TryGetValue(key, out var th);
            return new ExecutiveKpiCardDto(
                key, label, category, cVal, pVal, PctChange(cVal, pVal),
                unit, EvaluateTrafficLight(cVal, th), formula,
                th?.GreenThreshold, th?.YellowThreshold);
        }

        var cards = new List<ExecutiveKpiCardDto>
        {
            Card("current_ratio", "Tekuća likvidnost (Current Ratio)", "Likvidnost",
                cur.CurrentRatio, prev?.CurrentRatio, "ratio", "Tekuća sredstva / Kratkoročne obaveze"),
            Card("quick_ratio", "Ubrzana likvidnost (Quick Ratio)", "Likvidnost",
                cur.QuickRatio, prev?.QuickRatio, "ratio", "(Tekuća sredstva − Zalihe) / Kratkoročne obaveze"),
            Card("nwc", "Neto obrtni kapital (NWC)", "Likvidnost",
                cur.Nwc, prev?.Nwc, "currency", "Tekuća sredstva − Kratkoročne obaveze"),
            Card("net_debt_to_ebitda", "Neto dug / EBITDA", "Zaduženost",
                cur.NetDebtToEbitda, prev?.NetDebtToEbitda, "ratio",
                ltmEbitda.HasValue ? "(Finansijski dug − Gotovina) / LTM EBITDA" : "(Finansijski dug − Gotovina) / Anualizirana EBITDA"),
            Card("debt_to_equity", "Dug / Kapital (Debt-to-Equity)", "Zaduženost",
                cur.DebtToEquity, prev?.DebtToEquity, "ratio", "Ukupne obaveze / Ukupni kapital"),
            Card("roe", "Povrat na kapital (ROE)", "Profitabilnost",
                cur.RoePct, prev?.RoePct, "percent", "Anualizirana neto dobit / Ukupni kapital × 100"),
            Card("roa", "Povrat na imovinu (ROA)", "Profitabilnost",
                cur.RoaPct, prev?.RoaPct, "percent", "Anualizirana neto dobit / Ukupna aktiva × 100"),
            Card("ebitda_margin", "EBITDA marža", "Profitabilnost",
                cur.EbitdaMarginPct, prev?.EbitdaMarginPct, "percent", "EBITDA / Poslovni prihodi × 100"),
            Card("net_margin", "Neto marža", "Profitabilnost",
                cur.NetMarginPct, prev?.NetMarginPct, "percent", "Neto dobit / Ukupni prihodi × 100")
        };

        return new ExecutiveKpiDashboardDto(
            tenantId, tenantName, currency, periodLabel, compareLabel,
            ltmEbitda.HasValue,
            cur.CurrentAssets, cur.Inventory, cur.Cash, cur.Receivables,
            cur.ShortTermLiabilities, cur.LongTermLiabilities,
            cur.TotalEquity, cur.TotalAssets, cur.NetDebt, cur.Nwc,
            cur.EbitdaForDebt, cards);
    }

    public static WorkingCapitalDto ComputeWorkingCapital(
        Guid tenantId,
        string tenantName,
        string currency,
        string periodLabel,
        int periodDays,
        FinancialStatementResult bs,
        FinancialStatementResult bu,
        IReadOnlyList<TrialBalanceLine> currentTbLines,
        AgingSummaryDto? receivablesAging,
        AgingSummaryDto? payablesAging,
        IReadOnlyList<WorkingCapitalTrendPointDto> monthlyTrend,
        IReadOnlyList<KpiThresholdDto> thresholds)
    {
        var m = ExtractBalanceMetrics(bs, bu, currentTbLines, null, periodDays);
        var owc = Math.Round(m.Inventory + m.Receivables - m.Payables, 2);
        var owcPct = m.AnnualizedRevenue > 0m ? Math.Round(owc / m.AnnualizedRevenue * 100m, 1) : (decimal?)null;

        var dso = m.OpRevenue > 0m ? Math.Round(m.Receivables / m.OpRevenue * periodDays, 1) : (decimal?)null;
        var costBase = m.Cogs > 0m ? m.Cogs : m.OpExpenses;
        var dio = costBase > 0m ? Math.Round(m.Inventory / costBase * periodDays, 1) : (decimal?)null;
        var dpo = costBase > 0m ? Math.Round(m.Payables / costBase * periodDays, 1) : (decimal?)null;
        decimal? ccc = (dso.HasValue || dio.HasValue || dpo.HasValue)
            ? Math.Round((dso ?? 0m) + (dio ?? 0m) - (dpo ?? 0m), 1)
            : null;

        var cccTh = thresholds.FirstOrDefault(t => t.MetricKey == "ccc_days");
        var cccStatus = EvaluateTrafficLight(ccc, cccTh);

        return new WorkingCapitalDto(
            tenantId, tenantName, currency, periodLabel, periodDays,
            m.Receivables, m.Inventory, m.Payables, m.Cash,
            m.CurrentAssets, m.ShortTermLiabilities,
            m.Nwc, owc, owcPct,
            dso, dio, dpo, ccc, cccStatus,
            receivablesAging, payablesAging, monthlyTrend);
    }

    /// <summary>
    /// Detekcija anomalija: pomični prosjek prethodnih mjeseci (> thresholdPct, default 20%) + neprirodna salda po klasama.
    /// </summary>
    public static IReadOnlyList<EnhancedAnomalyDto> DetectRollingAnomalies(
        Jurisdiction jurisdiction,
        IReadOnlyList<TrialBalanceLine> currentTbLines,
        IReadOnlyDictionary<string, decimal> currentMonthAccountFlows,
        IReadOnlyDictionary<string, decimal> priorMonthsAverageFlows,
        IReadOnlyDictionary<string, AnomalyReview> existingReviews,
        decimal thresholdPct = 20m)
    {
        var list = new List<EnhancedAnomalyDto>();
        var cashPrefixes = LedgerService.GetCashAccountPrefixes(jurisdiction);

        EnhancedAnomalyDto Make(string key, string severity, string category, string? acc, string title, string explanation, decimal? cur, decimal? baseAmt, decimal? devPct)
        {
            existingReviews.TryGetValue(key, out var rev);
            return new EnhancedAnomalyDto(
                key, severity, category, acc, title, explanation, cur, baseAmt, devPct,
                rev?.Status.ToString() ?? AnomalyReviewStatus.Open.ToString(),
                rev?.Comment, rev?.ReviewedAt);
        }

        // 1. Neprirodna salda u bruto bilansu
        decimal totalClass5 = 0m;
        foreach (var line in currentTbLines)
        {
            var code = line.AccountCode.Trim();
            var net = Math.Round(line.CloseDebit - line.CloseCredit, 2);

            if (code.StartsWith('5')) totalClass5 += Math.Abs(net);

            // Negativna gotovina
            if (cashPrefixes.Any(p => code.StartsWith(p, StringComparison.Ordinal)) && net < 0m)
            {
                list.Add(Make($"NEG_CASH:{code}", "high", "Neprirodan saldo", code,
                    $"Negativan/potražni saldo na gotovini ({code})",
                    $"Konto {code} ({line.AccountName}) ima potražni saldo {Math.Abs(net):N2}.",
                    net, 0m, null));
            }
            // Aktiva u minusu (klase 0, 1, 2 izuzev konta ispravki vrijednosti koja završavaju na 9 ili 019/029/129/209/219/229)
            else if ((code.StartsWith('0') || code.StartsWith('1') || code.StartsWith('2')) && net < -100m && !IsContraAssetAccount(code))
            {
                list.Add(Make($"NEG_ASSET:{code}", "high", "Neprirodan saldo", code,
                    $"Aktiva u minusu na kontu {code}",
                    $"Aktivni konto {code} ({line.AccountName}) ima potražni saldo {Math.Abs(net):N2} (provjerite da nije ispravka ili pogrešno knjiženje).",
                    net, 0m, null));
            }
            // Dobavljači sa dugovnim saldom (43*)
            if (code.StartsWith("43", StringComparison.Ordinal) && net > 100m)
            {
                list.Add(Make($"DEBIT_PAYABLE:{code}", "medium", "Neprirodan saldo", code,
                    $"Dugovni saldo na dobavljačima ({code})",
                    $"Konto obaveza {code} ({line.AccountName}) ima dugovni saldo {net:N2} — provjerite nezatvorene avanse.",
                    net, 0m, null));
            }
            // Prihodi sa dugovnim saldom (60*/61*)
            if ((code.StartsWith("60", StringComparison.Ordinal) || code.StartsWith("61", StringComparison.Ordinal)) && net > 100m)
            {
                list.Add(Make($"DEBIT_REVENUE:{code}", "medium", "Neprirodan saldo", code,
                    $"Dugovni saldo na prihodima ({code})",
                    $"Konto prihoda {code} ({line.AccountName}) ima neto dugovni saldo {net:N2} — provjerite knjižna odobrenja.",
                    -net, 0m, null));
            }
        }

        // 2. Neuobičajena koncentracija na "ostalim troškovima" (559* / 579*)
        if (totalClass5 > 0m)
        {
            foreach (var line in currentTbLines.Where(l =>
                         l.AccountCode.StartsWith("559", StringComparison.Ordinal) ||
                         l.AccountCode.StartsWith("579", StringComparison.Ordinal)))
            {
                var amt = Math.Abs(line.CloseDebit - line.CloseCredit);
                var share = Math.Round(amt / totalClass5 * 100m, 1);
                if (amt >= 1000m && share >= 5.0m)
                {
                    list.Add(Make($"OTHER_EXPENSE_SPIKE:{line.AccountCode}", "medium", "Ostali troškovi", line.AccountCode,
                        $"Visok udio na ostalim troškovima ({line.AccountCode}: {share:N1}%)",
                        $"Konto {line.AccountCode} ({line.AccountName}) iznosi {amt:N2} ({share:N1}% ukupnih troškova klase 5) — preporučena reklasifikacija ili provjera.",
                        amt, null, share));
                }
            }
        }

        // 3. Odstupanje konta u odnosu na pomični prosjek prethodnih mjeseci (> thresholdPct)
        var nameLookup = currentTbLines
            .GroupBy(l => l.AccountCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().AccountName, StringComparer.OrdinalIgnoreCase);

        foreach (var (accCode, curVal) in currentMonthAccountFlows)
        {
            if (!accCode.StartsWith('5') && !accCode.StartsWith('6')) continue;
            var curAbs = Math.Abs(curVal);
            if (curAbs < 500m) continue;

            if (priorMonthsAverageFlows.TryGetValue(accCode, out var avgVal))
            {
                var avgAbs = Math.Abs(avgVal);
                if (avgAbs < 200m) continue;

                var pct = Math.Round((curAbs - avgAbs) / avgAbs * 100m, 1);
                if (Math.Abs(pct) >= thresholdPct)
                {
                    var name = nameLookup.GetValueOrDefault(accCode, accCode);
                    list.Add(Make($"ROLLING_DEV:{accCode}",
                        Math.Abs(pct) >= 50m ? "high" : "medium",
                        "Odstupanje od prosjeka",
                        accCode,
                        $"Konto {accCode} odstupio {pct:+0.0;-0.0}% od mjesečnog prosjeka",
                        $"Konto {accCode} ({name}) iznosi {curAbs:N2} naspram prosjeka prethodnih mjeseci {avgAbs:N2}.",
                        curAbs, avgAbs, pct));
                }
            }
        }

        return list
            .OrderBy(a => a.ReviewStatus == "Open" ? 0 : 1)
            .ThenBy(a => a.Severity == "high" ? 0 : a.Severity == "medium" ? 1 : 2)
            .ThenByDescending(a => Math.Abs(a.DeviationPct ?? 0m))
            .ToList();
    }

    private static bool IsContraAssetAccount(string code)
    {
        if (code.Length >= 3 && code[2] == '9') return true;
        if (code.EndsWith("9", StringComparison.Ordinal) && code.Length == 3) return true;
        return code.StartsWith("019", StringComparison.Ordinal) ||
               code.StartsWith("029", StringComparison.Ordinal) ||
               code.StartsWith("039", StringComparison.Ordinal) ||
               code.StartsWith("129", StringComparison.Ordinal) ||
               code.StartsWith("139", StringComparison.Ordinal) ||
               code.StartsWith("209", StringComparison.Ordinal) ||
               code.StartsWith("219", StringComparison.Ordinal) ||
               code.StartsWith("229", StringComparison.Ordinal);
    }

    private sealed record RawBalanceMetrics(
        decimal CurrentAssets, decimal Inventory, decimal Cash, decimal Receivables,
        decimal ShortTermLiabilities, decimal LongTermLiabilities, decimal Payables,
        decimal TotalEquity, decimal TotalAssets, decimal NetDebt, decimal Nwc,
        decimal OpRevenue, decimal TotalRevenue, decimal Cogs, decimal OpExpenses,
        decimal AnnualizedRevenue, decimal EbitdaForDebt,
        decimal? CurrentRatio, decimal? QuickRatio,
        decimal? NetDebtToEbitda, decimal? DebtToEquity,
        decimal? RoePct, decimal? RoaPct,
        decimal? EbitdaMarginPct, decimal? NetMarginPct);

    private static RawBalanceMetrics ExtractBalanceMetrics(
        FinancialStatementResult bs,
        FinancialStatementResult bu,
        IReadOnlyList<TrialBalanceLine> tbLines,
        decimal? ltmEbitda,
        int periodDays)
    {
        decimal Bs(string aop) => bs.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;
        decimal Bu(string aop) => bu.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;

        var isRs = bs.Jurisdiction == Jurisdiction.RS;
        var currentAssets = Bs(isRs ? "007" : "008");
        var inventory = Bs(isRs ? "008" : "009");
        var receivables = Bs(isRs ? "009" : "011");
        var cash = Bs(isRs ? "012" : "010");
        var totalAssets = bs.TotalAssets ?? Bs(isRs ? "014" : "015");

        var totalEquity = Bs("101");
        var longTermLiab = Bs("107");
        var shortTermLiab = Bs("110");
        var payables = Bs("112");

        // Finansijski dug iz bruto bilansa (413/414/415 dugoročni + 422/423 kratkoročni krediti), uz fallback na dugoročne + kratkoročne finansijske AOP
        decimal financialDebt = 0m;
        if (tbLines.Count > 0)
        {
            financialDebt = Math.Round(tbLines
                .Where(l =>
                    l.AccountCode.StartsWith("413", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("414", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("415", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("416", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("420", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("422", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("423", StringComparison.Ordinal) ||
                    l.AccountCode.StartsWith("424", StringComparison.Ordinal))
                .Sum(l => Math.Max(0m, l.CloseCredit - l.CloseDebit)), 2);
        }
        if (financialDebt == 0m)
        {
            financialDebt = Math.Round(Bs("108") + Bs("111"), 2);
        }
        var netDebt = Math.Round(financialDebt - cash, 2);
        var nwc = Math.Round(currentAssets - shortTermLiab, 2);

        var opRevenue = Bu("201");
        var totalRevenue = Math.Round(opRevenue + Bu("212") + Bu("214"), 2);
        var opExpenses = Bu("204");
        var cogs = Bu("205") + Bu("206");
        var ebit = Bu("211");
        var depreciation = Bu("209");
        var ebitda = Math.Round(ebit + depreciation, 2);
        var netResult = Math.Round(Bu("218") - Bu("219"), 2);

        var annualFactor = periodDays > 0 && periodDays < 360 ? 365m / periodDays : 1m;
        var annualizedNet = Math.Round(netResult * annualFactor, 2);
        var annualizedRev = Math.Round(opRevenue * annualFactor, 2);
        var ebitdaForDebt = ltmEbitda ?? Math.Round(ebitda * annualFactor, 2);

        decimal? SafeRatio(decimal num, decimal den) => den != 0m ? Math.Round(num / den, 2) : null;
        decimal? SafePct(decimal num, decimal den) => den != 0m ? Math.Round(num / den * 100m, 1) : null;

        var currentRatio = SafeRatio(currentAssets, shortTermLiab);
        var quickRatio = SafeRatio(currentAssets - inventory, shortTermLiab);
        var netDebtToEbitda = ebitdaForDebt > 0m ? SafeRatio(netDebt, ebitdaForDebt) : null;
        var debtToEquity = SafeRatio(longTermLiab + shortTermLiab, totalEquity);
        var roe = SafePct(annualizedNet, totalEquity);
        var roa = SafePct(annualizedNet, totalAssets);
        var ebitdaMargin = SafePct(ebitda, opRevenue);
        var netMargin = SafePct(netResult, totalRevenue);

        return new RawBalanceMetrics(
            currentAssets, inventory, cash, receivables,
            shortTermLiab, longTermLiab, payables,
            totalEquity, totalAssets, netDebt, nwc,
            opRevenue, totalRevenue, cogs, opExpenses,
            annualizedRev, ebitdaForDebt,
            currentRatio, quickRatio, netDebtToEbitda, debtToEquity,
            roe, roa, ebitdaMargin, netMargin);
    }
}
