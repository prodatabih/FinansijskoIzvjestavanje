using System.Text.Json;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record DimensionColumnPnlDto(
    string Code,
    string Name,
    bool IsOverheadCenter,
    decimal Revenue,
    decimal Cogs,
    decimal GrossProfit,
    decimal DirectOpex,
    decimal DirectEbitda,
    decimal AllocatedOverhead,
    decimal NetEbitdaAfterOverhead,
    decimal Depreciation,
    decimal NetContributionAfterOverhead,
    decimal? DirectEbitdaMarginPct,
    decimal? NetMarginAfterOverheadPct);

public sealed record OverheadAllocationDetailDto(
    string RuleName,
    string Method,
    decimal TotalOverheadPool,
    IReadOnlyDictionary<string, decimal> AllocatedByProfitCenter);

public sealed record DimensionPnlMatrixDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    string DimensionType, // "ProfitCenter" | "CostCenter" | "Project"
    bool OverheadApplied,
    decimal TotalRevenue,
    decimal TotalDirectEbitda,
    decimal TotalAllocatedOverhead,
    decimal TotalNetContribution,
    IReadOnlyList<DimensionColumnPnlDto> Columns,
    IReadOnlyList<OverheadAllocationDetailDto> Allocations);

/// <summary>
/// Deterministički engine za P&amp;L matricu po profitnim/troškovnim centrima i projektima + alokaciju zajedničkih troškova (Overhead).
/// </summary>
public static class DimensionControllingEngine
{
    public const string UnassignedCode = "NEDODIJELJENO";

    public static DimensionPnlMatrixDto ComputeMatrix(
        Guid tenantId,
        string tenantName,
        string currency,
        string periodLabel,
        DimensionType dimensionType,
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyList<ControllingDimension> definedDimensions,
        IReadOnlyList<OverheadAllocationRule> allocationRules,
        IReadOnlyList<PnlRuleDefinition> pnlRules,
        bool applyOverheadAllocation)
    {
        string ExtractCode(LedgerEntry e) => dimensionType switch
        {
            DimensionType.ProfitCenter => string.IsNullOrWhiteSpace(e.ProfitCenter) ? UnassignedCode : e.ProfitCenter.Trim(),
            DimensionType.CostCenter => string.IsNullOrWhiteSpace(e.CostCenter) ? UnassignedCode : e.CostCenter.Trim(),
            DimensionType.Project => string.IsNullOrWhiteSpace(e.ProjectCode) ? UnassignedCode : e.ProjectCode.Trim(),
            _ => UnassignedCode
        };

        var dimLookup = definedDimensions
            .Where(d => d.DimensionType == dimensionType)
            .ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);

        var allDimLookup = definedDimensions
            .ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);

        // Grupiši knjiženja po dimenziji
        var grouped = entries
            .GroupBy(ExtractCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // Uključi i definisane aktivne dimenzije koje nemaju prometa (sa 0)
        foreach (var d in definedDimensions.Where(d => d.DimensionType == dimensionType && d.IsActive))
        {
            if (!grouped.ContainsKey(d.Code))
                grouped[d.Code] = [];
        }

        // Izračunaj direktni P&L za svaku kolonu
        var rawColumns = new Dictionary<string, (string Name, bool IsOverhead, decimal Rev, decimal Cogs, decimal Gross, decimal Opex, decimal Ebitda, decimal Depr, decimal Net)>(StringComparer.OrdinalIgnoreCase);

        foreach (var (code, dimEntries) in grouped)
        {
            var flows = ManagementPnlEngine.FromLedgerEntries(dimEntries);
            var pnl = ManagementPnlEngine.ComputePnl(
                tenantId, tenantName, currency, periodLabel, "Period", "Ledger", null, flows, null, pnlRules);

            dimLookup.TryGetValue(code, out var def);
            var name = def?.Name ?? (code == UnassignedCode ? "Nedodijeljeno (bez dimenzije)" : code);
            var isOverhead = def?.IsOverheadCenter ?? false;

            rawColumns[code] = (name, isOverhead, pnl.Revenue, pnl.Cogs, pnl.GrossProfit, pnl.TotalOpex, pnl.Ebitda, pnl.Depreciation, pnl.NetProfit);
        }

        // Alokacija zajedničkih troškova (Overhead) samo na profitne centre koji NISU overhead i NISU Nedodijeljeno
        var allocatedPerCenter = rawColumns.Keys.ToDictionary(k => k, _ => 0m, StringComparer.OrdinalIgnoreCase);
        var allocationDetails = new List<OverheadAllocationDetailDto>();

        if (applyOverheadAllocation && dimensionType == DimensionType.ProfitCenter && allocationRules.Count > 0)
        {
            var targetCenters = rawColumns
                .Where(kv => !kv.Value.IsOverhead && !string.Equals(kv.Key, UnassignedCode, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (targetCenters.Count > 0)
            {
                foreach (var rule in allocationRules.Where(r => r.IsActive))
                {
                    var pool = ComputeOverheadPool(entries, rule, pnlRules);
                    if (pool <= 0m) continue;

                    var weights = ResolveWeights(rule, targetCenters, rawColumns, allDimLookup);
                    var distributed = DistributeExact(pool, weights);

                    foreach (var (pc, amt) in distributed)
                    {
                        allocatedPerCenter[pc] = Math.Round(allocatedPerCenter.GetValueOrDefault(pc) + amt, 2);
                    }

                    // Ako je izvor bio definisani overhead centar u matrici, prikaži negativan transfer iz njega da ukupno ostane nepromijenjeno
                    if (!string.IsNullOrWhiteSpace(rule.SourceCostCenter) && allocatedPerCenter.ContainsKey(rule.SourceCostCenter))
                    {
                        allocatedPerCenter[rule.SourceCostCenter] = Math.Round(allocatedPerCenter[rule.SourceCostCenter] - pool, 2);
                    }

                    allocationDetails.Add(new OverheadAllocationDetailDto(
                        rule.Name, rule.Method.ToString(), pool, distributed));
                }
            }
        }

        static decimal? Pct(decimal num, decimal den) => den != 0m ? Math.Round(num / den * 100m, 1) : null;

        var columns = rawColumns
            .OrderBy(kv => kv.Key == UnassignedCode ? 2 : kv.Value.IsOverhead ? 1 : 0)
            .ThenByDescending(kv => kv.Value.Rev)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv =>
            {
                var c = kv.Value;
                var alloc = allocatedPerCenter.GetValueOrDefault(kv.Key);
                var netEbitda = Math.Round(c.Ebitda - alloc, 2);
                var netContrib = Math.Round(c.Net - alloc, 2);
                return new DimensionColumnPnlDto(
                    kv.Key, c.Name, c.IsOverhead,
                    c.Rev, c.Cogs, c.Gross, c.Opex, c.Ebitda,
                    alloc, netEbitda, c.Depr, netContrib,
                    Pct(c.Ebitda, c.Rev), Pct(netContrib, c.Rev));
            })
            .ToList();

        var totalRev = Math.Round(columns.Sum(c => c.Revenue), 2);
        var totalDirectEbitda = Math.Round(columns.Sum(c => c.DirectEbitda), 2);
        var totalAlloc = Math.Round(allocationDetails.Sum(a => a.TotalOverheadPool), 2);
        var totalNetContrib = Math.Round(columns.Sum(c => c.NetContributionAfterOverhead), 2);

        return new DimensionPnlMatrixDto(
            tenantId, tenantName, currency, periodLabel, dimensionType.ToString(),
            applyOverheadAllocation, totalRev, totalDirectEbitda, totalAlloc, totalNetContrib,
            columns, allocationDetails);
    }

    private static decimal ComputeOverheadPool(
        IReadOnlyList<LedgerEntry> entries,
        OverheadAllocationRule rule,
        IReadOnlyList<PnlRuleDefinition> pnlRules)
    {
        IEnumerable<LedgerEntry> q = entries;

        if (!string.IsNullOrWhiteSpace(rule.SourceCostCenter))
        {
            var src = rule.SourceCostCenter.Trim();
            q = q.Where(e =>
                string.Equals(e.CostCenter, src, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.ProfitCenter, src, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(rule.SourceAccountPrefixes))
        {
            var prefixes = rule.SourceAccountPrefixes
                .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (prefixes.Length > 0)
            {
                q = q.Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
            }
        }
        else
        {
            // Ako nisu navedeni prefiksi, uzimamo samo troškove klase 5
            q = q.Where(e => e.AccountCode.StartsWith('5'));
        }

        // Neto rashod (Debit - Credit)
        var sum = Math.Round(q.Sum(e => e.Debit - e.Credit), 2);
        return Math.Max(0m, sum);
    }

    private static Dictionary<string, decimal> ResolveWeights(
        OverheadAllocationRule rule,
        IReadOnlyList<string> targetCenters,
        Dictionary<string, (string Name, bool IsOverhead, decimal Rev, decimal Cogs, decimal Gross, decimal Opex, decimal Ebitda, decimal Depr, decimal Net)> rawColumns,
        Dictionary<string, ControllingDimension> allDims)
    {
        var weights = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        if (rule.Method == OverheadAllocationMethod.FixedPercentage)
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, decimal>>(rule.FixedWeightsJson);
                if (parsed is not null)
                {
                    foreach (var tc in targetCenters)
                    {
                        var val = parsed.FirstOrDefault(kv => string.Equals(kv.Key, tc, StringComparison.OrdinalIgnoreCase)).Value;
                        if (val > 0m) weights[tc] = val;
                    }
                }
            }
            catch
            {
                // fallback ispod
            }
        }
        else if (rule.Method == OverheadAllocationMethod.Headcount)
        {
            foreach (var tc in targetCenters)
            {
                if (allDims.TryGetValue(tc, out var d) && d.Headcount.HasValue && d.Headcount.Value > 0m)
                    weights[tc] = d.Headcount.Value;
            }
        }
        else // RevenueShare
        {
            foreach (var tc in targetCenters)
            {
                var rev = rawColumns[tc].Rev;
                if (rev > 0m) weights[tc] = rev;
            }
        }

        // Fallback na ravnomjernu raspodjelu ako su svi drajveri 0
        if (weights.Count == 0 || weights.Values.Sum() <= 0m)
        {
            foreach (var tc in targetCenters) weights[tc] = 1m;
        }

        return weights;
    }

    private static Dictionary<string, decimal> DistributeExact(decimal pool, Dictionary<string, decimal> weights)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var keys = weights.Keys.ToList();
        var totalWeight = weights.Values.Sum();
        decimal allocated = 0m;

        for (var i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            if (i == keys.Count - 1)
            {
                result[k] = Math.Round(pool - allocated, 2);
            }
            else
            {
                var share = Math.Round(pool * (weights[k] / totalWeight), 2);
                result[k] = share;
                allocated += share;
            }
        }
        return result;
    }
}
