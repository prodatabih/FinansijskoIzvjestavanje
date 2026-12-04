using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record PnlRuleDefinition(
    string CategoryCode,
    string CategoryLabel,
    string AccountPrefix,
    int SortOrder);

public sealed record AccountFlowItem(
    string AccountCode,
    string AccountName,
    decimal Debit,
    decimal Credit);

public sealed record ManagementPnlLineDto(
    string Code,
    string Label,
    decimal Amount,
    decimal? CompareAmount,
    decimal? VarianceAmount,
    decimal? VariancePct,
    bool? IsFavorable,
    decimal? PercentOfRevenue,
    bool IsSubtotal,
    bool IsExpense,
    IReadOnlyList<string> AccountPrefixes);

public sealed record ManagementPnlResultDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    string Mode, // "Period" | "MoM" | "YoY" | "YTD" | "LTM"
    string DataSource, // "Ledger" | "TrialBalance"
    string? CompareLabel,
    decimal Revenue,
    decimal Cogs,
    decimal GrossProfit,
    decimal? GrossMarginPct,
    decimal TotalOpex,
    decimal Ebitda,
    decimal? EbitdaMarginPct,
    decimal Depreciation,
    decimal Ebit,
    decimal? EbitMarginPct,
    decimal Ebt,
    decimal NetProfit,
    decimal? NetMarginPct,
    IReadOnlyList<ManagementPnlLineDto> Lines);

public sealed record CostWaterfallStepDto(
    string Code,
    string Label,
    string StepType, // "revenue" | "cost" | "subtotal" | "other"
    decimal Amount,
    decimal PercentOfRevenue,
    decimal RunningAmount,
    decimal RunningPercentOfRevenue,
    IReadOnlyList<string> AccountPrefixes);

public sealed record CostWaterfallResultDto(
    Guid TenantId,
    string Currency,
    string PeriodLabel,
    decimal Revenue,
    decimal NetProfit,
    IReadOnlyList<CostWaterfallStepDto> Steps);

public sealed record MonthlyPnlPointDto(
    int Year,
    int Month,
    string Label,
    string DataSource,
    decimal Revenue,
    decimal Cogs,
    decimal GrossProfit,
    decimal TotalOpex,
    decimal Ebitda,
    decimal Ebit,
    decimal NetProfit,
    decimal? EbitdaMarginPct,
    decimal? NetMarginPct);

/// <summary>
/// Deterministički engine za Upravljački Bilans uspjeha (Management P&amp;L), Cost Waterfall i mjesečne serije (MoM/YoY/YTD/LTM).
/// </summary>
public static class ManagementPnlEngine
{
    public const string CatRevenue = "REVENUE";
    public const string CatCogs = "COGS";
    public const string CatOpexPayroll = "OPEX_PAYROLL";
    public const string CatOpexEnergy = "OPEX_ENERGY";
    public const string CatOpexMarketing = "OPEX_MARKETING";
    public const string CatOpexTransport = "OPEX_TRANSPORT";
    public const string CatOpexRentMaint = "OPEX_RENT_MAINT";
    public const string CatOpexServices = "OPEX_SERVICES";
    public const string CatOpexOther = "OPEX_OTHER";
    public const string CatDepreciation = "DEPRECIATION";
    public const string CatFinIncome = "FIN_INCOME";
    public const string CatFinExpense = "FIN_EXPENSE";
    public const string CatOtherIncome = "OTHER_INCOME";
    public const string CatOtherExpense = "OTHER_EXPENSE";
    public const string CatTax = "TAX";

    public static readonly IReadOnlyList<(string Code, string Label, bool IsExpense, int SortOrder)> CategoryMetadata =
    [
        (CatRevenue, "Prihodi od prodaje i poslovni prihodi", false, 10),
        (CatCogs, "Direktni troškovi (nabavna vrijednost robe i materijal)", true, 20),
        (CatOpexPayroll, "Troškovi plata i ličnih primanja", true, 30),
        (CatOpexEnergy, "Troškovi energije i goriva", true, 35),
        (CatOpexTransport, "Troškovi transporta i logistike", true, 40),
        (CatOpexMarketing, "Troškovi marketinga, reklame i sajmova", true, 45),
        (CatOpexRentMaint, "Troškovi zakupa i održavanja", true, 50),
        (CatOpexServices, "Proizvodne i neproizvodne usluge", true, 55),
        (CatOpexOther, "Ostali operativni troškovi", true, 60),
        (CatDepreciation, "Troškovi amortizacije i rezervisanja", true, 70),
        (CatFinIncome, "Finansijski prihodi", false, 80),
        (CatFinExpense, "Finansijski rashodi (kamate i kursne razlike)", true, 85),
        (CatOtherIncome, "Ostali i vanredni prihodi", false, 90),
        (CatOtherExpense, "Ostali i vanredni rashodi", true, 95),
        (CatTax, "Porez na dobit", true, 100)
    ];

    public static IReadOnlyList<PnlRuleDefinition> GetDefaultRules(Jurisdiction jurisdiction)
    {
        // FBiH i RS kontni okviri dijele osnovnu strukturu klasa 5, 6 i 7 uz male razlike na 53x/61x/65x
        var rules = new List<PnlRuleDefinition>
        {
            // Prihodi od prodaje i poslovni prihodi
            new(CatRevenue, "Prihodi od prodaje i poslovni prihodi", "60", 10),
            new(CatRevenue, "Prihodi od prodaje i poslovni prihodi", "61", 11),
            new(CatRevenue, "Prihodi od prodaje i poslovni prihodi", "62", 12),
            new(CatRevenue, "Prihodi od prodaje i poslovni prihodi", "63", 13),
            new(CatRevenue, "Prihodi od prodaje i poslovni prihodi", "64", 14),
            new(CatRevenue, "Prihodi od prodaje i poslovni prihodi", "65", 15),

            // Direktni troškovi (COGS): nabavna vrijednost prodate robe (50) i osnovni materijal (510, 511, 512)
            new(CatCogs, "Direktni troškovi (nabavna vrijednost robe i materijal)", "50", 20),
            new(CatCogs, "Direktni troškovi (nabavna vrijednost robe i materijal)", "510", 21),
            new(CatCogs, "Direktni troškovi (nabavna vrijednost robe i materijal)", "511", 22),
            new(CatCogs, "Direktni troškovi (nabavna vrijednost robe i materijal)", "512", 23),

            // Energenti i gorivo (513)
            new(CatOpexEnergy, "Troškovi energije i goriva", "513", 35),
            // Preostali materijal (51) pada u COGS ako nije 513
            new(CatCogs, "Direktni troškovi (nabavna vrijednost robe i materijal)", "51", 24),

            // Plate i lična primanja (52)
            new(CatOpexPayroll, "Troškovi plata i ličnih primanja", "52", 30),

            // Usluge razložene (53)
            new(CatOpexTransport, "Troškovi transporta i logistike", "531", 40),
            new(CatOpexRentMaint, "Troškovi zakupa i održavanja", "532", 50),
            new(CatOpexRentMaint, "Troškovi zakupa i održavanja", "533", 51),
            new(CatOpexMarketing, "Troškovi marketinga, reklame i sajmova", "535", 45),
            new(CatOpexServices, "Proizvodne i neproizvodne usluge", "53", 55),

            // Amortizacija i rezervisanja (54)
            new(CatDepreciation, "Troškovi amortizacije i rezervisanja", "54", 70),

            // Nematerijalni i ostali operativni troškovi (55)
            new(CatOpexOther, "Ostali operativni troškovi", "55", 60),

            // Finansijski prihodi / rashodi (66 / 56)
            new(CatFinIncome, "Finansijski prihodi", "66", 80),
            new(CatFinExpense, "Finansijski rashodi (kamate i kursne razlike)", "56", 85),

            // Ostali prihodi / rashodi (67, 68, 69 / 57, 58, 59)
            new(CatOtherIncome, "Ostali i vanredni prihodi", "67", 90),
            new(CatOtherIncome, "Ostali i vanredni prihodi", "68", 91),
            new(CatOtherIncome, "Ostali i vanredni prihodi", "69", 92),
            new(CatOtherExpense, "Ostali i vanredni rashodi", "57", 95),
            new(CatOtherExpense, "Ostali i vanredni rashodi", "58", 96),
            new(CatOtherExpense, "Ostali i vanredni rashodi", "59", 97),

            // Porez na dobit (72)
            new(CatTax, "Porez na dobit", "72", 100)
        };

        if (jurisdiction == Jurisdiction.RS)
        {
            // U RS se reklama/propaganda često knjiži na 535, zakup na 533, transport na 531 (već pokriveno)
            rules.Add(new(CatOpexServices, "Proizvodne i neproizvodne usluge", "530", 54));
        }

        return rules;
    }

    public static string? MatchCategory(string accountCode, IReadOnlyList<PnlRuleDefinition> rules)
    {
        if (string.IsNullOrWhiteSpace(accountCode))
            return null;

        var code = accountCode.Trim();
        PnlRuleDefinition? best = null;
        foreach (var r in rules)
        {
            if (code.StartsWith(r.AccountPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (best is null || r.AccountPrefix.Length > best.AccountPrefix.Length)
                    best = r;
            }
        }
        return best?.CategoryCode;
    }

    public static IReadOnlyList<string> GetPrefixesForCategory(string categoryCode, IReadOnlyList<PnlRuleDefinition> rules)
    {
        if (categoryCode == "OPEX_TOTAL")
        {
            string[] opexCats = [CatOpexPayroll, CatOpexEnergy, CatOpexTransport, CatOpexMarketing, CatOpexRentMaint, CatOpexServices, CatOpexOther];
            return rules.Where(r => opexCats.Contains(r.CategoryCode)).Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();
        }
        if (categoryCode == "GROSS_PROFIT")
            return rules.Where(r => r.CategoryCode is CatRevenue or CatCogs).Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();
        if (categoryCode == "EBITDA")
            return rules.Where(r => r.CategoryCode is CatRevenue or CatCogs or CatOpexPayroll or CatOpexEnergy or CatOpexTransport or CatOpexMarketing or CatOpexRentMaint or CatOpexServices or CatOpexOther)
                .Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();
        if (categoryCode == "EBIT")
            return rules.Where(r => r.CategoryCode != CatFinIncome && r.CategoryCode != CatFinExpense && r.CategoryCode != CatOtherIncome && r.CategoryCode != CatOtherExpense && r.CategoryCode != CatTax)
                .Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();
        if (categoryCode == "FIN_NET")
            return rules.Where(r => r.CategoryCode is CatFinIncome or CatFinExpense).Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();
        if (categoryCode == "OTHER_NET")
            return rules.Where(r => r.CategoryCode is CatOtherIncome or CatOtherExpense).Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();
        if (categoryCode is "EBT" or "NET_PROFIT")
            return rules.Select(r => r.AccountPrefix).Distinct().OrderBy(x => x).ToList();

        return rules
            .Where(r => string.Equals(r.CategoryCode, categoryCode, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.AccountPrefix)
            .Distinct()
            .OrderBy(x => x)
            .ToList();
    }

    public static Dictionary<string, decimal> AggregateCategories(
        IReadOnlyList<AccountFlowItem> flows,
        IReadOnlyList<PnlRuleDefinition> rules)
    {
        var totals = CategoryMetadata.ToDictionary(c => c.Code, _ => 0m, StringComparer.OrdinalIgnoreCase);
        var expenseSet = CategoryMetadata.Where(c => c.IsExpense).Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var f in flows)
        {
            var cat = MatchCategory(f.AccountCode, rules);
            if (cat is null) continue;

            // Prihodi su potražni (Credit - Debit), rashodi su dugovni (Debit - Credit)
            var amount = expenseSet.Contains(cat)
                ? f.Debit - f.Credit
                : f.Credit - f.Debit;

            totals[cat] = Math.Round(totals.GetValueOrDefault(cat) + amount, 2);
        }

        return totals;
    }

    public static ManagementPnlResultDto ComputePnl(
        Guid tenantId,
        string tenantName,
        string currency,
        string periodLabel,
        string mode,
        string dataSource,
        string? compareLabel,
        IReadOnlyList<AccountFlowItem> currentFlows,
        IReadOnlyList<AccountFlowItem>? compareFlows,
        IReadOnlyList<PnlRuleDefinition> rules)
    {
        var cur = AggregateCategories(currentFlows, rules);
        var cmp = compareFlows is not null ? AggregateCategories(compareFlows, rules) : null;

        return BuildResultFromTotals(tenantId, tenantName, currency, periodLabel, mode, dataSource, compareLabel, cur, cmp, rules);
    }

    public static ManagementPnlResultDto BuildResultFromTotals(
        Guid tenantId,
        string tenantName,
        string currency,
        string periodLabel,
        string mode,
        string dataSource,
        string? compareLabel,
        Dictionary<string, decimal> cur,
        Dictionary<string, decimal>? cmp,
        IReadOnlyList<PnlRuleDefinition> rules)
    {
        static decimal Get(Dictionary<string, decimal>? d, string key) =>
            d is not null && d.TryGetValue(key, out var v) ? Math.Round(v, 2) : 0m;

        static decimal? Pct(decimal num, decimal den) =>
            den != 0m ? Math.Round(num / den * 100m, 1) : null;

        var rev = Get(cur, CatRevenue);
        var cogs = Get(cur, CatCogs);
        var grossProfit = Math.Round(rev - cogs, 2);

        var payroll = Get(cur, CatOpexPayroll);
        var energy = Get(cur, CatOpexEnergy);
        var transport = Get(cur, CatOpexTransport);
        var marketing = Get(cur, CatOpexMarketing);
        var rentMaint = Get(cur, CatOpexRentMaint);
        var services = Get(cur, CatOpexServices);
        var otherOpex = Get(cur, CatOpexOther);
        var totalOpex = Math.Round(payroll + energy + transport + marketing + rentMaint + services + otherOpex, 2);

        var ebitda = Math.Round(grossProfit - totalOpex, 2);
        var depr = Get(cur, CatDepreciation);
        var ebit = Math.Round(ebitda - depr, 2);

        var finNet = Math.Round(Get(cur, CatFinIncome) - Get(cur, CatFinExpense), 2);
        var otherNet = Math.Round(Get(cur, CatOtherIncome) - Get(cur, CatOtherExpense), 2);
        var ebt = Math.Round(ebit + finNet + otherNet, 2);
        var tax = Get(cur, CatTax);
        var netProfit = Math.Round(ebt - tax, 2);

        // Uporedni totals
        decimal? CmpVal(Func<Dictionary<string, decimal>, decimal> calc) =>
            cmp is not null ? Math.Round(calc(cmp), 2) : null;

        ManagementPnlLineDto Line(string code, string label, decimal amt, decimal? cmpAmt, bool isSubtotal, bool isExpense)
        {
            decimal? diff = cmpAmt.HasValue ? Math.Round(amt - cmpAmt.Value, 2) : null;
            decimal? pct = cmpAmt.HasValue && cmpAmt.Value != 0m
                ? Math.Round((amt - cmpAmt.Value) / Math.Abs(cmpAmt.Value) * 100m, 1)
                : null;
            bool? favorable = diff.HasValue && diff.Value != 0m
                ? (isExpense ? diff.Value < 0m : diff.Value > 0m)
                : null;

            return new ManagementPnlLineDto(
                code, label, amt, cmpAmt, diff, pct, favorable,
                Pct(amt, rev), isSubtotal, isExpense,
                GetPrefixesForCategory(code, rules));
        }

        decimal CmpOpex(Dictionary<string, decimal> d) =>
            Get(d, CatOpexPayroll) + Get(d, CatOpexEnergy) + Get(d, CatOpexTransport) +
            Get(d, CatOpexMarketing) + Get(d, CatOpexRentMaint) + Get(d, CatOpexServices) + Get(d, CatOpexOther);

        decimal CmpGross(Dictionary<string, decimal> d) => Get(d, CatRevenue) - Get(d, CatCogs);
        decimal CmpEbitda(Dictionary<string, decimal> d) => CmpGross(d) - CmpOpex(d);
        decimal CmpEbit(Dictionary<string, decimal> d) => CmpEbitda(d) - Get(d, CatDepreciation);
        decimal CmpFinNet(Dictionary<string, decimal> d) => Get(d, CatFinIncome) - Get(d, CatFinExpense);
        decimal CmpOtherNet(Dictionary<string, decimal> d) => Get(d, CatOtherIncome) - Get(d, CatOtherExpense);
        decimal CmpEbt(Dictionary<string, decimal> d) => CmpEbit(d) + CmpFinNet(d) + CmpOtherNet(d);
        decimal CmpNet(Dictionary<string, decimal> d) => CmpEbt(d) - Get(d, CatTax);

        var lines = new List<ManagementPnlLineDto>
        {
            Line(CatRevenue, "Prihodi od prodaje i poslovni prihodi", rev, CmpVal(d => Get(d, CatRevenue)), false, false),
            Line(CatCogs, "Direktni troškovi (COGS / roba i materijal)", cogs, CmpVal(d => Get(d, CatCogs)), false, true),
            Line("GROSS_PROFIT", "Bruto dobit (Gross Profit)", grossProfit, CmpVal(CmpGross), true, false),
            Line(CatOpexPayroll, "Plate i lična primanja", payroll, CmpVal(d => Get(d, CatOpexPayroll)), false, true),
            Line(CatOpexEnergy, "Energija i gorivo", energy, CmpVal(d => Get(d, CatOpexEnergy)), false, true),
            Line(CatOpexTransport, "Transport i logistika", transport, CmpVal(d => Get(d, CatOpexTransport)), false, true),
            Line(CatOpexMarketing, "Marketing, reklama i sajmovi", marketing, CmpVal(d => Get(d, CatOpexMarketing)), false, true),
            Line(CatOpexRentMaint, "Zakup i održavanje", rentMaint, CmpVal(d => Get(d, CatOpexRentMaint)), false, true),
            Line(CatOpexServices, "Proizvodne i neproizvodne usluge", services, CmpVal(d => Get(d, CatOpexServices)), false, true),
            Line(CatOpexOther, "Ostali operativni troškovi", otherOpex, CmpVal(d => Get(d, CatOpexOther)), false, true),
            Line("OPEX_TOTAL", "Ukupni operativni troškovi (OPEX)", totalOpex, CmpVal(CmpOpex), true, true),
            Line("EBITDA", "EBITDA (dobit prije kamata, poreza i amortizacije)", ebitda, CmpVal(CmpEbitda), true, false),
            Line(CatDepreciation, "Amortizacija i rezervisanja", depr, CmpVal(d => Get(d, CatDepreciation)), false, true),
            Line("EBIT", "EBIT (operativna dobit)", ebit, CmpVal(CmpEbit), true, false),
            Line("FIN_NET", "Neto finansijski rezultat (prihodi − kamate/rashodi)", finNet, CmpVal(CmpFinNet), false, false),
            Line("OTHER_NET", "Neto ostali i vanredni rezultat", otherNet, CmpVal(CmpOtherNet), false, false),
            Line("EBT", "Dobit prije poreza (EBT)", ebt, CmpVal(CmpEbt), true, false),
            Line(CatTax, "Porez na dobit", tax, CmpVal(d => Get(d, CatTax)), false, true),
            Line("NET_PROFIT", "Neto dobit / gubitak", netProfit, CmpVal(CmpNet), true, false)
        };

        return new ManagementPnlResultDto(
            tenantId, tenantName, currency, periodLabel, mode, dataSource, compareLabel,
            rev, cogs, grossProfit, Pct(grossProfit, rev),
            totalOpex, ebitda, Pct(ebitda, rev),
            depr, ebit, Pct(ebit, rev),
            ebt, netProfit, Pct(netProfit, rev),
            lines);
    }

    public static CostWaterfallResultDto ComputeCostWaterfall(
        ManagementPnlResultDto pnl,
        IReadOnlyList<PnlRuleDefinition> rules)
    {
        var rev = pnl.Revenue;
        decimal Pct(decimal v) => rev != 0m ? Math.Round(v / rev * 100m, 1) : 0m;
        decimal LineAmt(string code) => pnl.Lines.FirstOrDefault(l => l.Code == code)?.Amount ?? 0m;

        var steps = new List<CostWaterfallStepDto>();
        var running = rev;

        steps.Add(new(CatRevenue, "Poslovni prihodi", "revenue", rev, Pct(rev), running, Pct(running),
            GetPrefixesForCategory(CatRevenue, rules)));

        void SubtractCost(string code, string label)
        {
            var amt = LineAmt(code);
            if (amt == 0m && code != CatCogs && code != CatOpexPayroll) return;
            running = Math.Round(running - amt, 2);
            steps.Add(new(code, label, "cost", -amt, -Pct(amt), running, Pct(running),
                GetPrefixesForCategory(code, rules)));
        }

        SubtractCost(CatCogs, "Direktni troškovi (COGS)");
        steps.Add(new("GROSS_PROFIT", "Bruto dobit", "subtotal", pnl.GrossProfit, Pct(pnl.GrossProfit), running, Pct(running),
            GetPrefixesForCategory("GROSS_PROFIT", rules)));

        SubtractCost(CatOpexPayroll, "Plate i doprinosi");
        SubtractCost(CatOpexEnergy, "Energija i gorivo");
        SubtractCost(CatOpexTransport, "Transport");
        SubtractCost(CatOpexMarketing, "Marketing i reklama");
        SubtractCost(CatOpexRentMaint, "Zakup i održavanje");
        SubtractCost(CatOpexServices, "Ostale usluge");
        SubtractCost(CatOpexOther, "Ostali OPEX");

        steps.Add(new("EBITDA", "EBITDA", "subtotal", pnl.Ebitda, Pct(pnl.Ebitda), running, Pct(running),
            GetPrefixesForCategory("EBITDA", rules)));

        SubtractCost(CatDepreciation, "Amortizacija");

        var finAndOther = Math.Round(LineAmt("FIN_NET") + LineAmt("OTHER_NET"), 2);
        if (finAndOther != 0m)
        {
            running = Math.Round(running + finAndOther, 2);
            steps.Add(new("FIN_OTHER", "Finansijski i ostali neto", "other", finAndOther, Pct(finAndOther), running, Pct(running),
                GetPrefixesForCategory("FIN_NET", rules).Concat(GetPrefixesForCategory("OTHER_NET", rules)).Distinct().ToList()));
        }

        SubtractCost(CatTax, "Porez na dobit");

        steps.Add(new("NET_PROFIT", "Neto rezultat", "subtotal", pnl.NetProfit, Pct(pnl.NetProfit), pnl.NetProfit, Pct(pnl.NetProfit),
            GetPrefixesForCategory("NET_PROFIT", rules)));

        return new CostWaterfallResultDto(pnl.TenantId, pnl.Currency, pnl.PeriodLabel, rev, pnl.NetProfit, steps);
    }

    public static IReadOnlyList<AccountFlowItem> FromTrialBalanceLines(IReadOnlyList<TrialBalanceLine> lines) =>
        lines.Select(l => new AccountFlowItem(
            l.AccountCode,
            l.AccountName,
            l.CloseDebit,
            l.CloseCredit)).ToList();

    public static IReadOnlyList<AccountFlowItem> FromLedgerEntries(IEnumerable<LedgerEntry> entries) =>
        entries
            .GroupBy(e => e.AccountCode, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AccountFlowItem(
                g.Key,
                g.FirstOrDefault()?.Description ?? g.Key,
                Math.Round(g.Sum(x => x.Debit), 2),
                Math.Round(g.Sum(x => x.Credit), 2)))
            .ToList();
}
