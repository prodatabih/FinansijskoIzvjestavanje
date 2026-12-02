using FinIzv.Application.Services;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record KpiMetricDto(
    string Key,
    string Label,
    decimal? CurrentValue,
    decimal? PreviousValue,
    decimal? ChangePct,
    string Unit); // "currency" | "percent" | "ratio" | "days"

public sealed record KpiSummaryDto(
    decimal Revenue,
    decimal Expenses,
    decimal GrossProfit,
    decimal? GrossMarginPct,
    decimal Ebitda,
    decimal? EbitdaMarginPct,
    decimal NetResult,
    decimal? NetMarginPct,
    decimal CashBalance,
    decimal ReceivablesBalance,
    decimal PayablesBalance,
    decimal? CurrentLiquidityRatio,
    decimal? DebtToAssetsPct,
    decimal? DsoDays,
    decimal? DpoDays,
    IReadOnlyList<KpiMetricDto> Cards);

public sealed record AccountingAnomalyDto(
    string Severity, // "high" | "medium" | "low"
    string Category,
    string? AccountCode,
    string Title,
    string Explanation,
    decimal? CurrentAmount,
    decimal? PreviousAmount,
    decimal? DeviationPct);

/// <summary>
/// Deterministički obračun finansijskih pokazatelja (KPI) i detekcija računovodstvenih anomalija.
/// Kad je imenilac 0, vraća null (UI prikazuje 'n/a', nikad '0 %').
/// </summary>
public static class KpiAndAnomalyEngine
{
    public static KpiSummaryDto ComputeKpis(
        FinancialStatementResult bs,
        FinancialStatementResult bu,
        FinancialStatementResult? prevBs,
        FinancialStatementResult? prevBu,
        int periodDays)
    {
        var cur = ExtractRaw(bs, bu, periodDays);
        var prev = prevBs is not null && prevBu is not null ? ExtractRaw(prevBs, prevBu, periodDays) : null;

        static decimal? PctChange(decimal? c, decimal? p) =>
            c.HasValue && p.HasValue && p.Value != 0m
                ? Math.Round((c.Value - p.Value) / Math.Abs(p.Value) * 100m, 1)
                : null;

        var cards = new List<KpiMetricDto>
        {
            new("revenue", "Ukupni prihodi", cur.Revenue, prev?.Revenue, PctChange(cur.Revenue, prev?.Revenue), "currency"),
            new("expenses", "Ukupni rashodi", cur.Expenses, prev?.Expenses, PctChange(cur.Expenses, prev?.Expenses), "currency"),
            new("gross_margin", "Bruto marža", cur.GrossMarginPct, prev?.GrossMarginPct, PctChange(cur.GrossMarginPct, prev?.GrossMarginPct), "percent"),
            new("ebitda", "EBITDA", cur.Ebitda, prev?.Ebitda, PctChange(cur.Ebitda, prev?.Ebitda), "currency"),
            new("net_result", "Neto rezultat", cur.NetResult, prev?.NetResult, PctChange(cur.NetResult, prev?.NetResult), "currency"),
            new("cash", "Stanje gotovine", cur.Cash, prev?.Cash, PctChange(cur.Cash, prev?.Cash), "currency"),
            new("receivables", "Potraživanja od kupaca", cur.Receivables, prev?.Receivables, PctChange(cur.Receivables, prev?.Receivables), "currency"),
            new("payables", "Obaveze prema dobavljačima", cur.Payables, prev?.Payables, PctChange(cur.Payables, prev?.Payables), "currency"),
            new("liquidity", "Tekuća likvidnost", cur.CurrentLiquidity, prev?.CurrentLiquidity, PctChange(cur.CurrentLiquidity, prev?.CurrentLiquidity), "ratio"),
            new("debt_ratio", "Zaduženost", cur.DebtRatioPct, prev?.DebtRatioPct, PctChange(cur.DebtRatioPct, prev?.DebtRatioPct), "percent"),
            new("dso", "DSO (dani naplate)", cur.Dso, prev?.Dso, PctChange(cur.Dso, prev?.Dso), "days"),
            new("dpo", "DPO (dani plaćanja)", cur.Dpo, prev?.Dpo, PctChange(cur.Dpo, prev?.Dpo), "days")
        };

        return new KpiSummaryDto(
            cur.Revenue, cur.Expenses, cur.GrossProfit, cur.GrossMarginPct,
            cur.Ebitda, cur.EbitdaMarginPct, cur.NetResult, cur.NetMarginPct,
            cur.Cash, cur.Receivables, cur.Payables,
            cur.CurrentLiquidity, cur.DebtRatioPct, cur.Dso, cur.Dpo, cards);
    }

    public static IReadOnlyList<AccountingAnomalyDto> DetectAnomalies(
        Jurisdiction jurisdiction,
        IReadOnlyList<TrialBalanceLine> currentLines,
        IReadOnlyList<TrialBalanceLine>? compareLines,
        KpiSummaryDto kpis,
        KpiSummaryDto? prevKpis,
        decimal thresholdPct = 30m)
    {
        var anomalies = new List<AccountingAnomalyDto>();
        var cashPrefixes = LedgerService.GetCashAccountPrefixes(jurisdiction);

        // 1. Nelogična salda po kontima
        foreach (var line in currentLines)
        {
            var net = line.CloseDebit - line.CloseCredit;
            if (cashPrefixes.Any(p => line.AccountCode.StartsWith(p, StringComparison.Ordinal)) && net < 0m)
            {
                anomalies.Add(new AccountingAnomalyDto(
                    "high", "Nelogičan saldo", line.AccountCode,
                    $"Potražni saldo na gotovini ({line.AccountCode})",
                    $"Konto {line.AccountCode} ({line.AccountName}) ima negativan/potražni saldo {Math.Abs(net):N2}.",
                    net, null, null));
            }
            if (line.AccountCode.StartsWith("432", StringComparison.Ordinal) && net > 0m)
            {
                anomalies.Add(new AccountingAnomalyDto(
                    "medium", "Nelogičan saldo", line.AccountCode,
                    $"Dugovni saldo na dobavljačima ({line.AccountCode})",
                    $"Konto {line.AccountCode} ({line.AccountName}) ima dugovni saldo {net:N2} — provjerite avanse.",
                    net, null, null));
            }
        }

        // 2. Velika odstupanja konta troškova i prihoda u odnosu na uporedni period
        if (compareLines is not null && compareLines.Count > 0)
        {
            var prevMap = compareLines.ToDictionary(l => l.AccountCode, l => Math.Abs(l.CloseDebit - l.CloseCredit), StringComparer.OrdinalIgnoreCase);

            foreach (var line in currentLines)
            {
                if (!line.AccountCode.StartsWith('5') && !line.AccountCode.StartsWith('6'))
                    continue;

                var curAbs = Math.Abs(line.CloseDebit - line.CloseCredit);
                if (curAbs < 500m) continue; // zanemari sitna konta ispod 500 KM

                if (prevMap.TryGetValue(line.AccountCode, out var prevAbs) && prevAbs >= 500m)
                {
                    var pct = Math.Round((curAbs - prevAbs) / prevAbs * 100m, 1);
                    if (Math.Abs(pct) >= thresholdPct)
                    {
                        anomalies.Add(new AccountingAnomalyDto(
                            Math.Abs(pct) >= 60m ? "high" : "medium",
                            "Značajno odstupanje",
                            line.AccountCode,
                            $"Odstupanje na kontu {line.AccountCode} ({pct:+0.0;-0.0}%)",
                            $"Konto {line.AccountCode} ({line.AccountName}) iznosi {curAbs:N2} naspram {prevAbs:N2} u uporednom periodu.",
                            curAbs, prevAbs, pct));
                    }
                }
            }
        }

        // 3. Poslovni rizici (likvidnost i raskorak prihoda i gotovine)
        if (kpis.CurrentLiquidityRatio.HasValue && kpis.CurrentLiquidityRatio.Value < 1.0m)
        {
            anomalies.Add(new AccountingAnomalyDto(
                "high", "Rizik likvidnosti", null,
                $"Tekuća likvidnost ispod 1,0 ({kpis.CurrentLiquidityRatio.Value:N2})",
                "Kratkoročne obaveze premašuju tekuća sredstva, što ukazuje na potencijalni pritisak na novčani tok.",
                kpis.CurrentLiquidityRatio, prevKpis?.CurrentLiquidityRatio, null));
        }

        if (prevKpis is not null && kpis.Revenue > prevKpis.Revenue && kpis.CashBalance < prevKpis.CashBalance * 0.85m)
        {
            anomalies.Add(new AccountingAnomalyDto(
                "medium", "Raskorak prihoda i gotovine", null,
                "Rast prihoda uz pad stanja gotovine",
                $"Prihodi su porasli sa {prevKpis.Revenue:N2} na {kpis.Revenue:N2}, dok je gotovina pala sa {prevKpis.CashBalance:N2} na {kpis.CashBalance:N2} — provjerite naplatu potraživanja.",
                kpis.CashBalance, prevKpis.CashBalance, null));
        }

        return anomalies.OrderBy(a => a.Severity == "high" ? 0 : a.Severity == "medium" ? 1 : 2).ToList();
    }

    private sealed record RawKpis(
        decimal Revenue, decimal Expenses, decimal GrossProfit, decimal? GrossMarginPct,
        decimal Ebitda, decimal? EbitdaMarginPct, decimal NetResult, decimal? NetMarginPct,
        decimal Cash, decimal Receivables, decimal Payables,
        decimal? CurrentLiquidity, decimal? DebtRatioPct, decimal? Dso, decimal? Dpo);

    private static RawKpis ExtractRaw(FinancialStatementResult bs, FinancialStatementResult bu, int periodDays)
    {
        decimal Bs(string aop) => bs.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;
        decimal Bu(string aop) => bu.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;

        var isRs = bs.Jurisdiction == Jurisdiction.RS;
        var currentAssets = Bs(isRs ? "007" : "008");
        var cash = Bs(isRs ? "012" : "010");
        var receivables = Bs(isRs ? "009" : "011");
        var totalAssets = bs.TotalAssets ?? Bs(isRs ? "014" : "015");
        var longTermLiab = Bs("107");
        var shortTermLiab = Bs("110");
        var payables = Bs("112");

        var opRevenue = Bu("201");
        var totalRevenue = Math.Round(opRevenue + Bu("212") + Bu("214"), 2);
        var opExpenses = Bu("204");
        var totalExpenses = Math.Round(opExpenses + Bu("213") + Bu("215") + Bu("217"), 2);
        var cogs = Bu("205") + Bu("206");
        var grossProfit = Math.Round(opRevenue - cogs, 2);
        var ebit = Bu("211");
        var depreciation = Bu("209");
        var ebitda = Math.Round(ebit + depreciation, 2);
        var netResult = Math.Round(Bu("218") - Bu("219"), 2);

        decimal? SafePct(decimal num, decimal den) => den != 0m ? Math.Round(num / den * 100m, 1) : null;
        decimal? SafeRatio(decimal num, decimal den) => den != 0m ? Math.Round(num / den, 2) : null;

        var grossMargin = SafePct(grossProfit, opRevenue);
        var ebitdaMargin = SafePct(ebitda, opRevenue);
        var netMargin = SafePct(netResult, totalRevenue);
        var liquidity = SafeRatio(currentAssets, shortTermLiab);
        var debtPct = SafePct(longTermLiab + shortTermLiab, totalAssets);
        var dso = opRevenue > 0m ? Math.Round(receivables / opRevenue * periodDays, 1) : (decimal?)null;
        var costBase = cogs > 0m ? cogs : opExpenses;
        var dpo = costBase > 0m ? Math.Round(payables / costBase * periodDays, 1) : (decimal?)null;

        return new RawKpis(
            totalRevenue, totalExpenses, grossProfit, grossMargin,
            ebitda, ebitdaMargin, netResult, netMargin,
            cash, receivables, payables, liquidity, debtPct, dso, dpo);
    }
}
