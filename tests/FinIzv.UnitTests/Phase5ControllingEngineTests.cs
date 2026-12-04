using FinIzv.Application.Engine;
using FinIzv.Domain.Entities;
using Xunit;

namespace FinIzv.UnitTests;

public sealed class Phase5ControllingEngineTests
{
    [Fact]
    public void ManagementPnl_And_CostWaterfall_Compute_Exact_Margins()
    {
        var rules = ManagementPnlEngine.GetDefaultRules(Jurisdiction.FBiH);
        var flows = new List<AccountFlowItem>
        {
            new("6010", "Prihodi od prodaje robe", 0m, 100000m),
            new("5010", "Nabavna vrijednost prodate robe", 40000m, 0m),
            new("5200", "Bruto plate", 20000m, 0m),
            new("5350", "Troškovi marketinga", 5000m, 0m),
            new("5400", "Amortizacija", 4000m, 0m),
            new("5620", "Rashodi kamata", 1000m, 0m),
            new("7210", "Porez na dobit", 3000m, 0m)
        };

        var pnl = ManagementPnlEngine.ComputePnl(
            Guid.NewGuid(), "Test d.o.o.", "BAM", "2025", "Period", "TrialBalance", null, flows, null, rules);

        Assert.Equal(100000m, pnl.Revenue);
        Assert.Equal(40000m, pnl.Cogs);
        Assert.Equal(60000m, pnl.GrossProfit);
        Assert.Equal(60.0m, pnl.GrossMarginPct);
        Assert.Equal(25000m, pnl.TotalOpex);
        Assert.Equal(35000m, pnl.Ebitda);
        Assert.Equal(35.0m, pnl.EbitdaMarginPct);
        Assert.Equal(4000m, pnl.Depreciation);
        Assert.Equal(31000m, pnl.Ebit);
        Assert.Equal(30000m, pnl.Ebt);
        Assert.Equal(27000m, pnl.NetProfit);
        Assert.Equal(27.0m, pnl.NetMarginPct);

        var waterfall = ManagementPnlEngine.ComputeCostWaterfall(pnl, rules);
        Assert.Equal(100000m, waterfall.Revenue);
        Assert.Equal(27000m, waterfall.NetProfit);
        Assert.Equal(27.0m, waterfall.Steps.Last().RunningPercentOfRevenue);
    }

    [Fact]
    public void Budget_DistributeAnnualAmount_Reconciles_To_Exact_Penny()
    {
        var even = BudgetAndForecastEngine.DistributeAnnualAmount(100000m);
        Assert.Equal(12, even.Length);
        Assert.Equal(100000m, even.Sum());

        var weights = new decimal[] { 1, 1, 1, 2, 2, 3, 3, 3, 2, 2, 1, 1 };
        var seasonal = BudgetAndForecastEngine.DistributeAnnualAmount(123456.78m, weights);
        Assert.Equal(123456.78m, seasonal.Sum());
        Assert.True(seasonal[5] > seasonal[0]);
    }

    [Fact]
    public void WhatIf_Simulator_Computes_Exact_Ebitda_And_Cash_Impact()
    {
        var rules = ManagementPnlEngine.GetDefaultRules(Jurisdiction.RS);
        var flows = new List<AccountFlowItem>
        {
            new("6010", "Prihodi", 0m, 200000m),
            new("5010", "COGS", 100000m, 0m),
            new("5200", "Plate", 40000m, 0m),
            new("5350", "Ostali OPEX", 20000m, 0m),
            new("5400", "Amortizacija", 10000m, 0m),
            new("7210", "Porez", 3000m, 0m)
        };

        var basePnl = ManagementPnlEngine.ComputePnl(
            Guid.NewGuid(), "Sim d.o.o.", "BAM", "2025", "Period", "TrialBalance", null, flows, null, rules);

        // Scenario: prihodi -10%, plate +5%, DSO +10 dana
        var sim = BudgetAndForecastEngine.SimulateWhatIf(
            basePnl, baselineCash: 50000m, periodDays: 365,
            new WhatIfParametersDto(RevenueDeltaPct: -10m, PayrollDeltaPct: 5m, DsoDeltaDays: 10m, TaxRatePct: 10m));

        Assert.Equal(180000m, sim.SimulatedRevenue);
        Assert.Equal(90000m, sim.SimulatedGrossProfit); // 180k - 90k
        Assert.Equal(28000m, sim.SimulatedEbitda);      // 90k - (42k + 20k)
        Assert.Equal(18000m, sim.SimulatedEbit);        // 28k - 10k
        Assert.Equal(16200m, sim.SimulatedNetProfit);   // 18k - 1.8k porez
        Assert.True(sim.WorkingCapitalCashImpact < 0m); // +10 dana DSO vezuje keš
        Assert.True(sim.SimulatedEndingCash < 50000m);
    }

    [Fact]
    public void DimensionControlling_Matrix_Applies_Exact_Overhead_Allocation()
    {
        var tenantId = Guid.NewGuid();
        var periodId = Guid.NewGuid();
        var pnlRules = ManagementPnlEngine.GetDefaultRules(Jurisdiction.FBiH);

        var entries = new List<LedgerEntry>
        {
            // PC-A: prihod 75.000, direktni trošak 25.000 -> EBITDA 50.000
            new() { TenantId = tenantId, FiscalPeriodId = periodId, AccountCode = "6010", Credit = 75000m, ProfitCenter = "PC-A" },
            new() { TenantId = tenantId, FiscalPeriodId = periodId, AccountCode = "5010", Debit = 25000m, ProfitCenter = "PC-A" },
            // PC-B: prihod 25.000, direktni trošak 10.000 -> EBITDA 15.000
            new() { TenantId = tenantId, FiscalPeriodId = periodId, AccountCode = "6010", Credit = 25000m, ProfitCenter = "PC-B" },
            new() { TenantId = tenantId, FiscalPeriodId = periodId, AccountCode = "5010", Debit = 10000m, ProfitCenter = "PC-B" },
            // Uprava (overhead): trošak 10.000 -> raspodjela po prihodima: 7.500 na PC-A, 2.500 na PC-B
            new() { TenantId = tenantId, FiscalPeriodId = periodId, AccountCode = "5200", Debit = 10000m, ProfitCenter = "MT-UPR", CostCenter = "MT-UPR" }
        };

        var dims = new List<ControllingDimension>
        {
            new() { TenantId = tenantId, DimensionType = DimensionType.ProfitCenter, Code = "PC-A", Name = "Poslovnica A", Headcount = 10 },
            new() { TenantId = tenantId, DimensionType = DimensionType.ProfitCenter, Code = "PC-B", Name = "Poslovnica B", Headcount = 5 },
            new() { TenantId = tenantId, DimensionType = DimensionType.ProfitCenter, Code = "MT-UPR", Name = "Uprava", IsOverheadCenter = true }
        };

        var rules = new List<OverheadAllocationRule>
        {
            new()
            {
                TenantId = tenantId,
                Name = "Raspodjela uprave po prihodu",
                SourceCostCenter = "MT-UPR",
                Method = OverheadAllocationMethod.RevenueShare,
                IsActive = true
            }
        };

        var matrix = DimensionControllingEngine.ComputeMatrix(
            tenantId, "Centri d.o.o.", "BAM", "2025",
            DimensionType.ProfitCenter, entries, dims, rules, pnlRules, applyOverheadAllocation: true);

        var pcA = matrix.Columns.Single(c => c.Code == "PC-A");
        var pcB = matrix.Columns.Single(c => c.Code == "PC-B");

        Assert.Equal(50000m, pcA.DirectEbitda);
        Assert.Equal(7500m, pcA.AllocatedOverhead);
        Assert.Equal(42500m, pcA.NetEbitdaAfterOverhead);

        Assert.Equal(15000m, pcB.DirectEbitda);
        Assert.Equal(2500m, pcB.AllocatedOverhead);
        Assert.Equal(12500m, pcB.NetEbitdaAfterOverhead);
        Assert.Equal(10000m, matrix.TotalAllocatedOverhead);
    }

    [Fact]
    public void RollingAnomalies_Detects_Deviation_Over_20Pct_And_Unnatural_Balances()
    {
        var tbLines = new List<TrialBalanceLine>
        {
            new() { AccountCode = "2000", AccountName = "Žiro račun", CloseDebit = 0m, CloseCredit = 500m },
            new() { AccountCode = "4320", AccountName = "Dobavljači u zemlji", CloseDebit = 1200m, CloseCredit = 0m },
            new() { AccountCode = "5350", AccountName = "Marketing", CloseDebit = 3000m, CloseCredit = 0m }
        };

        var curFlows = new Dictionary<string, decimal> { ["5350"] = 3000m };
        var priorAvg = new Dictionary<string, decimal> { ["5350"] = 2000m }; // +50% > 20%

        var anomalies = ExecutiveControllingEngine.DetectRollingAnomalies(
            Jurisdiction.FBiH, tbLines, curFlows, priorAvg, new Dictionary<string, AnomalyReview>(), thresholdPct: 20m);

        Assert.Contains(anomalies, a => a.AnomalyKey == "NEG_CASH:2000");
        Assert.Contains(anomalies, a => a.AnomalyKey == "DEBIT_PAYABLE:4320");
        Assert.Contains(anomalies, a => a.AnomalyKey == "ROLLING_DEV:5350" && a.DeviationPct == 50.0m);
    }
}
