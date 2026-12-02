using FinIzv.Application.Services;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record CashFlowLineDto(
    string Code,
    string Label,
    string Section, // "OPERATIVNI" | "INVESTICIJSKI" | "FINANSIJSKI" | "USKLADJENJE"
    bool IsSubtotal,
    decimal Amount);

public sealed record CashFlowResultDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    string? ComparePeriodLabel,
    string Method, // "Indirect" | "Direct"
    decimal OperatingCashFlow,
    decimal InvestingCashFlow,
    decimal FinancingCashFlow,
    decimal NetCashChange,
    decimal OpeningCashBalance,
    decimal ClosingCashBalance,
    decimal ExpectedClosingCash,
    bool IsCashReconciled,
    decimal ReconciliationDifference,
    IReadOnlyList<CashFlowLineDto> Lines);

public sealed record EquityChangeRowDto(
    string Description,
    decimal ShareCapital,
    decimal Reserves,
    decimal RetainedEarnings,
    decimal AccumulatedLoss,
    decimal CurrentResult,
    decimal TotalEquity);

public sealed record EquityChangesResultDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string PeriodLabel,
    string? ComparePeriodLabel,
    decimal OpeningTotalEquity,
    decimal ClosingTotalEquity,
    IReadOnlyList<EquityChangeRowDto> Rows);

/// <summary>
/// Deterministički obračun Izvještaja o novčanim tokovima (indirektna i direktna metoda)
/// i Izvještaja o promjenama na kapitalu sa automatskim usklađenjem gotovine.
/// </summary>
public static class CashFlowAndEquityEngine
{
    public static CashFlowResultDto ComputeIndirectCashFlow(
        FinancialStatementResult currentBs,
        FinancialStatementResult? prevBs,
        FinancialStatementResult currentBu)
    {
        decimal CurBs(string aop) => currentBs.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;
        decimal PrevBs(string aop) => prevBs?.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;
        decimal CurBu(string aop) => currentBu.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;

        var isRs = currentBs.Jurisdiction == Jurisdiction.RS;
        // Razlika u AOP brojevima između FBiH i RS šeme
        var aopFixedAssets = "001";
        var aopInventory = isRs ? "008" : "009";
        var aopCash = isRs ? "012" : "010";
        var aopReceivables = isRs ? new[] { "009", "010", "011" } : new[] { "011", "012", "013" };
        var aopAvr = isRs ? "013" : "014";

        decimal SumCur(params string[] aops) => aops.Sum(CurBs);
        decimal SumPrev(params string[] aops) => aops.Sum(PrevBs);

        var netProfit = CurBu("218") - CurBu("219");
        var depreciation = CurBu("209");

        // Operativni radni kapital
        var deltaInventory = -(CurBs(aopInventory) - PrevBs(aopInventory));
        var deltaReceivables = -(SumCur(aopReceivables) - SumPrev(aopReceivables));
        var deltaAvr = -(CurBs(aopAvr) - PrevBs(aopAvr));
        var deltaOperatingLiabilities =
            (CurBs("112") + CurBs("113") + CurBs("114") + CurBs("115") + CurBs("108")) -
            (PrevBs("112") + PrevBs("113") + PrevBs("114") + PrevBs("115") + PrevBs("108"));

        var operatingCf = Math.Round(netProfit + depreciation + deltaInventory + deltaReceivables + deltaAvr + deltaOperatingLiabilities, 2);

        // Investicijski tok: nabavka/otuđenje stalnih sredstava (promjena neto knjigovodstvene vrijednosti + amortizacija)
        var deltaFixedAssets = -(CurBs(aopFixedAssets) - PrevBs(aopFixedAssets) + depreciation);
        var investingCf = Math.Round(deltaFixedAssets, 2);

        // Finansijski tok: promjena kapitala (bez tekuće dobiti), dugoročnih i kratkoročnih kredita
        var deltaShareCapitalAndReserves = (CurBs("102") + CurBs("103")) - (PrevBs("102") + PrevBs("103"));
        var prevTotalRetained = PrevBs("104") + PrevBs("105") + PrevBs("106");
        var curRetainedOnly = CurBs("104") + CurBs("105");
        var dividendsOrEquityDistributions = curRetainedOnly - prevTotalRetained;
        var deltaLongTermDebt = CurBs("109") - PrevBs("109");
        var deltaShortTermDebt = CurBs("111") - PrevBs("111");

        var financingCf = Math.Round(deltaShareCapitalAndReserves + dividendsOrEquityDistributions + deltaLongTermDebt + deltaShortTermDebt, 2);

        var netCashChange = Math.Round(operatingCf + investingCf + financingCf, 2);
        var openingCash = Math.Round(PrevBs(aopCash), 2);
        var closingCash = Math.Round(CurBs(aopCash), 2);
        var expectedClosing = Math.Round(openingCash + netCashChange, 2);
        var diff = Math.Round(closingCash - expectedClosing, 2);

        var lines = new List<CashFlowLineDto>
        {
            new("CF-01", "Neto rezultat perioda", "OPERATIVNI", false, netProfit),
            new("CF-02", "Usklađenje za amortizaciju i rezervisanja", "OPERATIVNI", false, depreciation),
            new("CF-03", "Promjena zaliha", "OPERATIVNI", false, Math.Round(deltaInventory, 2)),
            new("CF-04", "Promjena potraživanja i kratkoročnih plasmana", "OPERATIVNI", false, Math.Round(deltaReceivables, 2)),
            new("CF-05", "Promjena aktivnih vremenskih razgraničenja", "OPERATIVNI", false, Math.Round(deltaAvr, 2)),
            new("CF-06", "Promjena operativnih obaveza i PVR", "OPERATIVNI", false, Math.Round(deltaOperatingLiabilities, 2)),
            new("CF-10", "I. NETO GOTOVINSKI TOK IZ POSLOVNIH AKTIVNOSTI", "OPERATIVNI", true, operatingCf),

            new("CF-11", "Nabavka / otuđenje stalnih sredstava (neto)", "INVESTICIJSKI", false, investingCf),
            new("CF-20", "II. NETO GOTOVINSKI TOK IZ INVESTICIJSKIH AKTIVNOSTI", "INVESTICIJSKI", true, investingCf),

            new("CF-21", "Promjena osnovnog kapitala i rezervi", "FINANSIJSKI", false, Math.Round(deltaShareCapitalAndReserves, 2)),
            new("CF-22", "Raspodjela dobiti / isplata dividendi i ostale promjene kapitala", "FINANSIJSKI", false, Math.Round(dividendsOrEquityDistributions, 2)),
            new("CF-23", "Promjena dugoročnih finansijskih obaveza", "FINANSIJSKI", false, Math.Round(deltaLongTermDebt, 2)),
            new("CF-24", "Promjena kratkoročnih finansijskih obaveza", "FINANSIJSKI", false, Math.Round(deltaShortTermDebt, 2)),
            new("CF-30", "III. NETO GOTOVINSKI TOK IZ FINANSIJSKIH AKTIVNOSTI", "FINANSIJSKI", true, financingCf),

            new("CF-40", "NETO POVEĆANJE / SMANJENJE GOTOVINE (I + II + III)", "USKLADJENJE", true, netCashChange),
            new("CF-41", "Gotovina na početku perioda", "USKLADJENJE", false, openingCash),
            new("CF-42", "Gotovina na kraju perioda (po Bilansu stanja)", "USKLADJENJE", true, closingCash)
        };

        return new CashFlowResultDto(
            currentBs.TenantId, currentBs.TenantName, currentBs.Currency,
            currentBs.PeriodLabel, prevBs?.PeriodLabel,
            "Indirect", operatingCf, investingCf, financingCf, netCashChange,
            openingCash, closingCash, expectedClosing, diff == 0m, diff, lines);
    }

    public static CashFlowResultDto ComputeDirectCashFlow(
        FinancialStatementResult currentBs,
        FinancialStatementResult? prevBs,
        IReadOnlyList<LedgerEntry> cashLedgerEntries)
    {
        var isRs = currentBs.Jurisdiction == Jurisdiction.RS;
        var aopCash = isRs ? "012" : "010";
        var openingCash = Math.Round(prevBs?.Lines.FirstOrDefault(l => l.AopCode == aopCash)?.CurrentAmount ?? 0m, 2);
        var closingCash = Math.Round(currentBs.Lines.FirstOrDefault(l => l.AopCode == aopCash)?.CurrentAmount ?? 0m, 2);

        decimal opIn = 0m, opOutSuppliers = 0m, opOutSalaries = 0m, opOutTax = 0m;
        decimal invIn = 0m, invOut = 0m;
        decimal finIn = 0m, finOut = 0m;

        foreach (var e in cashLedgerEntries)
        {
            var desc = $"{e.Description} {e.PartnerName}".ToLowerInvariant();
            if (desc.Contains("kredit") || desc.Contains("zajam") || desc.Contains("dividen") || desc.Contains("kapital") || desc.Contains("kamat"))
            {
                finIn += e.Debit;
                finOut += e.Credit;
            }
            else if (desc.Contains("oprem") || desc.Contains("osnovn") || desc.Contains("nekretn") || desc.Contains("vozil") || desc.Contains("investic"))
            {
                invIn += e.Debit;
                invOut += e.Credit;
            }
            else if (desc.Contains("plat") || desc.Contains("zarad") || desc.Contains("doprinos"))
            {
                opOutSalaries += e.Credit;
                opIn += e.Debit;
            }
            else if (desc.Contains("pdv") || desc.Contains("porez") || desc.Contains("uino"))
            {
                opOutTax += e.Credit;
                opIn += e.Debit;
            }
            else
            {
                opIn += e.Debit;
                opOutSuppliers += e.Credit;
            }
        }

        var operatingCf = Math.Round(opIn - opOutSuppliers - opOutSalaries - opOutTax, 2);
        var investingCf = Math.Round(invIn - invOut, 2);
        var financingCf = Math.Round(finIn - finOut, 2);
        var netChange = Math.Round(operatingCf + investingCf + financingCf, 2);
        var expectedClosing = Math.Round(openingCash + netChange, 2);
        var diff = Math.Round(closingCash - expectedClosing, 2);

        var lines = new List<CashFlowLineDto>
        {
            new("DCF-01", "Prilivi gotovine od kupaca i poslovanja", "OPERATIVNI", false, Math.Round(opIn, 2)),
            new("DCF-02", "Odlivi gotovine dobavljačima i za operativne troškove", "OPERATIVNI", false, -Math.Round(opOutSuppliers, 2)),
            new("DCF-03", "Odlivi za plate i doprinose zaposlenih", "OPERATIVNI", false, -Math.Round(opOutSalaries, 2)),
            new("DCF-04", "Odlivi za PDV i poreze", "OPERATIVNI", false, -Math.Round(opOutTax, 2)),
            new("DCF-10", "I. NETO GOTOVINSKI TOK IZ POSLOVNIH AKTIVNOSTI", "OPERATIVNI", true, operatingCf),

            new("DCF-11", "Prilivi od prodaje stalnih sredstava", "INVESTICIJSKI", false, Math.Round(invIn, 2)),
            new("DCF-12", "Odlivi za nabavku stalnih sredstava", "INVESTICIJSKI", false, -Math.Round(invOut, 2)),
            new("DCF-20", "II. NETO GOTOVINSKI TOK IZ INVESTICIJSKIH AKTIVNOSTI", "INVESTICIJSKI", true, investingCf),

            new("DCF-21", "Prilivi od kredita i uplata kapitala", "FINANSIJSKI", false, Math.Round(finIn, 2)),
            new("DCF-22", "Otplata kredita, kamata i dividendi", "FINANSIJSKI", false, -Math.Round(finOut, 2)),
            new("DCF-30", "III. NETO GOTOVINSKI TOK IZ FINANSIJSKIH AKTIVNOSTI", "FINANSIJSKI", true, financingCf),

            new("DCF-40", "NETO PROMJENA GOTOVINE (I + II + III)", "USKLADJENJE", true, netChange),
            new("DCF-41", "Gotovina na početku perioda", "USKLADJENJE", false, openingCash),
            new("DCF-42", "Gotovina na kraju perioda (po Bilansu stanja)", "USKLADJENJE", true, closingCash)
        };

        return new CashFlowResultDto(
            currentBs.TenantId, currentBs.TenantName, currentBs.Currency,
            currentBs.PeriodLabel, prevBs?.PeriodLabel,
            "Direct", operatingCf, investingCf, financingCf, netChange,
            openingCash, closingCash, expectedClosing, diff == 0m, diff, lines);
    }

    public static EquityChangesResultDto ComputeEquityChanges(
        FinancialStatementResult currentBs,
        FinancialStatementResult? prevBs,
        FinancialStatementResult currentBu)
    {
        decimal Cur(string aop) => currentBs.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;
        decimal Prev(string aop) => prevBs?.Lines.FirstOrDefault(l => l.AopCode == aop)?.CurrentAmount ?? 0m;

        var openCap = Prev("102");
        var openRes = Prev("103");
        var openRet = Prev("104");
        var openLoss = Prev("105");
        var openCur = Prev("106");
        var openTotal = Math.Round(openCap + openRes + openRet + openLoss + openCur, 2);

        var closeCap = Cur("102");
        var closeRes = Cur("103");
        var closeRet = Cur("104");
        var closeLoss = Cur("105");
        var closeCur = Cur("106");
        var closeTotal = Math.Round(closeCap + closeRes + closeRet + closeLoss + closeCur, 2);

        var netResult = Math.Round(
            (currentBu.Lines.FirstOrDefault(l => l.AopCode == "218")?.CurrentAmount ?? 0m) -
            (currentBu.Lines.FirstOrDefault(l => l.AopCode == "219")?.CurrentAmount ?? 0m), 2);

        var rows = new List<EquityChangeRowDto>
        {
            new("Početno stanje kapitala", openCap, openRes, openRet, openLoss, openCur, openTotal),
            new("Prenos rezultata prethodnog perioda", 0m, 0m, openCur > 0 ? openCur : 0m, openCur < 0 ? openCur : 0m, -openCur, 0m),
            new("Ostale promjene kapitala, rezervi i raspodjela dobiti",
                Math.Round(closeCap - openCap, 2),
                Math.Round(closeRes - openRes, 2),
                Math.Round(closeRet - openRet - (openCur > 0 ? openCur : 0m), 2),
                Math.Round(closeLoss - openLoss - (openCur < 0 ? openCur : 0m), 2),
                Math.Round(closeCur - netResult, 2),
                Math.Round(closeTotal - openTotal - netResult, 2)),
            new("Neto dobitak / gubitak tekućeg perioda", 0m, 0m, 0m, 0m, netResult, netResult),
            new("Krajnje stanje kapitala", closeCap, closeRes, closeRet, closeLoss, closeCur, closeTotal)
        };

        return new EquityChangesResultDto(
            currentBs.TenantId, currentBs.TenantName, currentBs.Currency,
            currentBs.PeriodLabel, prevBs?.PeriodLabel,
            openTotal, closeTotal, rows);
    }
}
