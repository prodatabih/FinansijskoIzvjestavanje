using System.Text;
using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record ExpenseCategoryVarianceDto(
    string AopCode,
    string Label,
    decimal CurrentAmount,
    decimal? PreviousAmount,
    decimal? VarianceAmount,
    decimal? VariancePct);

public sealed record MonthlyOverviewDto(
    Guid TenantId,
    string TenantName,
    string TenantJib,
    string Currency,
    bool IsVip,
    Guid FiscalPeriodId,
    string PeriodLabel,
    string? ComparePeriodLabel,
    KpiSummaryDto Kpis,
    IReadOnlyList<ExpenseCategoryVarianceDto> TopExpenseCategories,
    AgingSummaryDto? ReceivablesAging,
    IReadOnlyList<TopPartnerDto> TopCustomers,
    IReadOnlyList<TopPartnerDto> TopSuppliers,
    IReadOnlyList<AccountingAnomalyDto> Anomalies,
    IReadOnlyList<string> ExecutiveSummaryBullets,
    DateTimeOffset GeneratedAt);

public sealed record FinancialNotesDto(
    Guid Id,
    Guid TenantId,
    Guid FiscalPeriodId,
    string PeriodLabel,
    int Version,
    string MarkdownContent,
    NotesStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SaveNotesRequest(string MarkdownContent, bool Approve = false);

/// <summary>
/// VIP mjesečni menadžerski pregled, Cash Flow, Promjene na kapitalu, KPI/anomalije i AI-asistirane Bilješke uz FI.
/// </summary>
public sealed class ManagementReportingService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    AccountingEngineService accountingEngine,
    LedgerService ledgerService,
    AccountingPolicyService policyService,
    IAiClient aiClient,
    IPhase2Exporter phase2Exporter,
    IAuditService audit)
{
    public async Task<CashFlowResultDto> GetCashFlowAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string method = "indirect",
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var curBs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, null, ct);
        var curBu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, null, ct);

        FinancialStatementResult? prevBs = null;
        if (compareFiscalPeriodId.HasValue)
            prevBs = await accountingEngine.ComputeStatementAsync(tenantId, compareFiscalPeriodId.Value, StatementType.BalanceSheet, null, ct);

        if (string.Equals(method, "direct", StringComparison.OrdinalIgnoreCase))
        {
            var prefixes = LedgerService.GetCashAccountPrefixes(curBs.Jurisdiction);
            var entries = await db.LedgerEntries.AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.FiscalPeriodId == fiscalPeriodId)
                .ToListAsync(ct);
            var cashEntries = entries.Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.Ordinal))).ToList();
            return CashFlowAndEquityEngine.ComputeDirectCashFlow(curBs, prevBs, cashEntries);
        }

        return CashFlowAndEquityEngine.ComputeIndirectCashFlow(curBs, prevBs, curBu);
    }

    public async Task<EquityChangesResultDto> GetEquityChangesAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var curBs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, null, ct);
        var curBu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, null, ct);

        FinancialStatementResult? prevBs = null;
        if (compareFiscalPeriodId.HasValue)
            prevBs = await accountingEngine.ComputeStatementAsync(tenantId, compareFiscalPeriodId.Value, StatementType.BalanceSheet, null, ct);

        return CashFlowAndEquityEngine.ComputeEquityChanges(curBs, prevBs, curBu);
    }

    public async Task<KpiSummaryDto> GetKpisAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var curBs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, null, ct);
        var curBu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, null, ct);

        FinancialStatementResult? prevBs = null;
        FinancialStatementResult? prevBu = null;
        if (compareFiscalPeriodId.HasValue)
        {
            prevBs = await accountingEngine.ComputeStatementAsync(tenantId, compareFiscalPeriodId.Value, StatementType.BalanceSheet, null, ct);
            prevBu = await accountingEngine.ComputeStatementAsync(tenantId, compareFiscalPeriodId.Value, StatementType.IncomeStatement, null, ct);
        }

        var periodDays = period.Month == 0 ? 365 : Math.Max(30, period.Month * 30);
        return KpiAndAnomalyEngine.ComputeKpis(curBs, curBu, prevBs, prevBu, periodDays);
    }

    public async Task<IReadOnlyList<AccountingAnomalyDto>> DetectAnomaliesAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        decimal thresholdPct = 30m,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var curImport = await db.TrialBalanceImports.AsNoTracking()
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion, ct)
            ?? throw DomainException.PreconditionFailed("NO_TRIAL_BALANCE", "Bruto bilans nije uvezen za ovaj period.");

        var curLines = await db.TrialBalanceLines.AsNoTracking().Where(l => l.ImportId == curImport.Id).ToListAsync(ct);

        List<TrialBalanceLine>? cmpLines = null;
        if (compareFiscalPeriodId.HasValue)
        {
            var cmpImport = await db.TrialBalanceImports.AsNoTracking()
                .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == compareFiscalPeriodId.Value && i.IsActiveVersion, ct);
            if (cmpImport is not null)
                cmpLines = await db.TrialBalanceLines.AsNoTracking().Where(l => l.ImportId == cmpImport.Id).ToListAsync(ct);
        }

        var curKpis = await GetKpisAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        KpiSummaryDto? prevKpis = compareFiscalPeriodId.HasValue
            ? await GetKpisAsync(tenantId, compareFiscalPeriodId.Value, null, ct)
            : null;

        return KpiAndAnomalyEngine.DetectAnomalies(tenant.Jurisdiction, curLines, cmpLines, curKpis, prevKpis, thresholdPct);
    }

    public async Task<MonthlyOverviewDto> GetMonthlyOverviewAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var curBu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, compareFiscalPeriodId, ct);
        var kpis = await GetKpisAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        var anomalies = await DetectAnomaliesAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, 30m, ct);

        // Top kategorije poslovnih troškova
        var expenses = curBu.Lines
            .Where(l => l.Section == "RASHODI" && l.LineType == SchemaLineType.Detail && l.CurrentAmount > 0m)
            .Select(l => new ExpenseCategoryVarianceDto(l.AopCode, l.Label, l.CurrentAmount, l.CompareAmount, l.ChangeAmount, l.ChangePercent))
            .OrderByDescending(e => e.CurrentAmount)
            .ToList();

        // Analitika kartica (ako postoje za ovaj period)
        var hasLedger = await db.LedgerEntries.AsNoTracking()
            .AnyAsync(e => e.TenantId == tenantId && e.FiscalPeriodId == fiscalPeriodId, ct);

        AgingSummaryDto? aging = null;
        IReadOnlyList<TopPartnerDto> topCustomers = [];
        IReadOnlyList<TopPartnerDto> topSuppliers = [];

        if (hasLedger)
        {
            aging = await ledgerService.ComputeAgingAsync(tenantId, fiscalPeriodId, "Receivables", null, ct);
            topCustomers = await ledgerService.GetTopPartnersAsync(tenantId, fiscalPeriodId, "Customers", 10, ct);
            topSuppliers = await ledgerService.GetTopPartnersAsync(tenantId, fiscalPeriodId, "Suppliers", 10, ct);
        }

        var bullets = await BuildExecutiveSummaryAsync(tenant.Name, tenant.Currency, curBu.PeriodLabel, kpis, anomalies, aging, ct);

        return new MonthlyOverviewDto(
            tenant.Id, tenant.Name, tenant.TaxIdJib, tenant.Currency, tenant.IsVip,
            fiscalPeriodId, curBu.PeriodLabel, curBu.ComparePeriodLabel,
            kpis, expenses, aging, topCustomers, topSuppliers, anomalies, bullets, DateTimeOffset.UtcNow);
    }

    public async Task<(byte[] Bytes, string FileName, string ContentType)> ExportMonthlyOverviewAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId,
        string format,
        CancellationToken ct = default)
    {
        var overview = await GetMonthlyOverviewAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        var safePeriod = overview.PeriodLabel.Replace(" ", "_").Replace("(", "").Replace(")", "");

        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return (phase2Exporter.ExportMonthlyDashboardXlsx(overview),
                $"vip_pregled_{safePeriod}.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            return (phase2Exporter.ExportMonthlyDashboardPdf(overview),
                $"vip_pregled_{safePeriod}.pdf",
                "application/pdf");
        }

        throw DomainException.Validation("EXPORT_FORMAT_INVALID", "Podržani formati izvoza su 'xlsx' i 'pdf'.");
    }

    public async Task<FinancialNotesDto?> GetLatestNotesAsync(Guid tenantId, Guid fiscalPeriodId, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var item = await db.FinancialNotes.AsNoTracking()
            .Include(n => n.FiscalPeriod)
            .Where(n => n.TenantId == tenantId && n.FiscalPeriodId == fiscalPeriodId)
            .OrderByDescending(n => n.Version)
            .FirstOrDefaultAsync(ct);

        return item is null ? null : ToNotesDto(item);
    }

    public async Task<FinancialNotesDto> GenerateNotesDraftAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var bs = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, compareFiscalPeriodId, ct);
        var bu = await accountingEngine.ComputeStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, compareFiscalPeriodId, ct);
        var cf = await GetCashFlowAsync(tenantId, fiscalPeriodId, "indirect", compareFiscalPeriodId, ct);
        var eq = await GetEquityChangesAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);

        var period = await db.FiscalPeriods.AsNoTracking().FirstAsync(p => p.Id == fiscalPeriodId, ct);
        var policy = await policyService.GetActiveForYearAsync(tenantId, period.Year, ct);

        var markdown = await BuildNotesMarkdownAsync(bs, bu, cf, eq, policy, ct);

        var lastVersion = await db.FinancialNotes
            .Where(n => n.TenantId == tenantId && n.FiscalPeriodId == fiscalPeriodId)
            .MaxAsync(n => (int?)n.Version, ct) ?? 0;

        var entity = new FinancialNotesDraft
        {
            TenantId = tenantId,
            FiscalPeriodId = fiscalPeriodId,
            Version = lastVersion + 1,
            MarkdownContent = markdown,
            Status = NotesStatus.Draft,
            CreatedByUserId = currentUser.UserId ?? Guid.Empty,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        db.FinancialNotes.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FinancialNotes", entity.Id.ToString(), "DraftGenerated", tenantId,
            changes: new { period = period.DisplayLabel, entity.Version }, ct: ct);

        entity.FiscalPeriod = period;
        return ToNotesDto(entity);
    }

    public async Task<FinancialNotesDto> UpdateNotesAsync(Guid notesId, SaveNotesRequest request, CancellationToken ct = default)
    {
        var entity = await db.FinancialNotes
            .Include(n => n.FiscalPeriod)
            .FirstOrDefaultAsync(n => n.Id == notesId, ct)
            ?? throw DomainException.NotFound("NOTES_NOT_FOUND", "Bilješke uz finansijske izvještaje nisu pronađene.");

        if (!await tenantScope.CanAccessTenantAsync(entity.TenantId, ct))
            throw DomainException.NotFound("NOTES_NOT_FOUND", "Bilješke uz finansijske izvještaje nisu pronađene.");

        if (string.IsNullOrWhiteSpace(request.MarkdownContent))
            throw DomainException.Validation("NOTES_EMPTY", "Sadržaj bilješki ne može biti prazan.");

        entity.MarkdownContent = request.MarkdownContent.Trim();
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        if (request.Approve)
        {
            entity.Status = NotesStatus.Approved;
            entity.ApprovedByUserId = currentUser.UserId;
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FinancialNotes", entity.Id.ToString(), request.Approve ? "Approved" : "Updated", entity.TenantId, ct: ct);
        return ToNotesDto(entity);
    }

    private async Task<IReadOnlyList<string>> BuildExecutiveSummaryAsync(
        string tenantName,
        string currency,
        string periodLabel,
        KpiSummaryDto kpis,
        IReadOnlyList<AccountingAnomalyDto> anomalies,
        AgingSummaryDto? aging,
        CancellationToken ct)
    {
        if (!string.Equals(aiClient.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                const string sys = "Napiši 3 do 5 kratkih, jasnih izvršnih zaključaka za direktora na bosanskom (ijekavica). Koristi ISKLJUČIVO dostavljene determinističke brojeve — nikada ne računaj nove. Vrati svaku tačku u novom redu bez numeracije.";
                var payload = JsonSerializer.Serialize(new { tenantName, currency, periodLabel, kpis, anomaliesCount = anomalies.Count, agingTotal = aging?.GrandTotal, agingOver90 = aging?.TotalOver90 });
                var raw = await aiClient.CompleteAsync(sys, payload, ct);
                var lines = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(l => l.TrimStart('-', '•', '*', ' '))
                    .Where(l => l.Length > 10)
                    .Take(5)
                    .ToList();
                if (lines.Count > 0) return lines;
            }
            catch
            {
                // Fallback na deterministički narativ
            }
        }

        var bullets = new List<string>
        {
            $"U periodu {periodLabel} firma {tenantName} ostvarila je ukupne prihode od {kpis.Revenue:N2} {currency} uz ukupne rashode od {kpis.Expenses:N2} {currency} i neto rezultat od {kpis.NetResult:N2} {currency}.",
            $"EBITDA iznosi {kpis.Ebitda:N2} {currency}" + (kpis.GrossMarginPct.HasValue ? $", dok bruto marža iznosi {kpis.GrossMarginPct.Value:N1} %." : "."),
            $"Stanje gotovine iznosi {kpis.CashBalance:N2} {currency}, potraživanja od kupaca {kpis.ReceivablesBalance:N2} {currency}, a obaveze prema dobavljačima {kpis.PayablesBalance:N2} {currency}."
        };

        if (kpis.CurrentLiquidityRatio.HasValue)
        {
            var liqAssessment = kpis.CurrentLiquidityRatio.Value >= 1.5m ? "stabilnu kratkoročnu likvidnost"
                : kpis.CurrentLiquidityRatio.Value >= 1.0m ? "zadovoljavajuću likvidnost uz potrebu praćenja"
                : "povišen rizik likvidnosti (ispod 1,0)";
            bullets.Add($"Koeficijent tekuće likvidnosti je {kpis.CurrentLiquidityRatio.Value:N2}, što ukazuje na {liqAssessment}.");
        }

        if (aging is not null && aging.TotalOver90 > 0m)
            bullets.Add($"U starosnoj strukturi potraživanja izdvojeno je {aging.TotalOver90:N2} {currency} starijih od 90 dana — preporučuje se prioritetna naplata.");
        else if (anomalies.Count > 0)
            bullets.Add($"Sistem je detektovao {anomalies.Count} anomalija za pregled računovođe (najvažnija: {anomalies[0].Title}).");

        return bullets;
    }

    private async Task<string> BuildNotesMarkdownAsync(
        FinancialStatementResult bs,
        FinancialStatementResult bu,
        CashFlowResultDto cf,
        EquityChangesResultDto eq,
        AccountingPolicyDto? policy,
        CancellationToken ct)
    {
        if (!string.Equals(aiClient.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                const string sys = "Sastavi nacrt Bilješki uz finansijske izvještaje na bosanskom (ijekavica) u Markdown formatu. Koristi ISKLJUČIVO dostavljene determinističke brojeve i odobrenu poslovnu politiku.";
                var payload = JsonSerializer.Serialize(new
                {
                    firma = bs.TenantName,
                    jib = bs.TenantJib,
                    entitet = bs.Jurisdiction.ToString(),
                    period = bs.PeriodLabel,
                    valuta = bs.Currency,
                    politika = policy?.ExtractedRules,
                    aktiva = bs.TotalAssets,
                    pasiva = bs.TotalLiabilitiesAndEquity,
                    prihodi = bu.Lines.FirstOrDefault(l => l.AopCode == "201")?.CurrentAmount,
                    rashodi = bu.Lines.FirstOrDefault(l => l.AopCode == "204")?.CurrentAmount,
                    netoDobit = bu.Lines.FirstOrDefault(l => l.AopCode == "218")?.CurrentAmount,
                    novcaniTokovi = new { cf.OperatingCashFlow, cf.InvestingCashFlow, cf.FinancingCashFlow, cf.ClosingCashBalance }
                });
                var generated = await aiClient.CompleteAsync(sys, payload, ct);
                if (!string.IsNullOrWhiteSpace(generated) && generated.Length > 100)
                    return generated;
            }
            catch
            {
                // Fallback na strukturirani deterministički nacrt
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine($"# Bilješke uz finansijske izvještaje — {bs.TenantName}");
        sb.AppendLine();
        sb.AppendLine($"**JIB:** {bs.TenantJib} | **Entitet / Okvir:** {bs.Jurisdiction} | **Period:** {bs.PeriodLabel} | **Valuta:** {bs.Currency}");
        sb.AppendLine();
        sb.AppendLine("## 1. Opšti podaci i osnova pripreme");
        sb.AppendLine($"Finansijski izvještaji društva **{bs.TenantName}** za period **{bs.PeriodLabel}** sastavljeni su u skladu sa važećim računovodstvenim propisima za jurisdikciju **{bs.Jurisdiction}** i Međunarodnim standardima finansijskog izvještavanja (MRS/MSFI).");
        sb.AppendLine();
        sb.AppendLine("## 2. Značajne računovodstvene politike");
        if (policy is not null)
        {
            sb.AppendLine($"- **Vrednovanje zaliha:** {policy.ExtractedRules.InventoryValuationMethod}");
            sb.AppendLine($"- **Priznavanje prihoda:** {policy.ExtractedRules.RevenueRecognitionPolicy}");
            if (policy.ExtractedRules.MaterialityThresholdBam.HasValue)
                sb.AppendLine($"- **Prag materijalnosti:** {policy.ExtractedRules.MaterialityThresholdBam.Value:N2} {bs.Currency}");
            sb.AppendLine("- **Stope amortizacije:**");
            foreach (var dep in policy.ExtractedRules.DepreciationRules)
                sb.AppendLine($"  - {dep.AssetGroup}: {dep.Method} ({dep.AnnualRatePct:N1} %)");
            foreach (var rule in policy.ExtractedRules.SpecificAccountRules)
                sb.AppendLine($"- {rule}");
        }
        else
        {
            sb.AppendLine("Poslovna politika za ovu fiskalnu godinu još nije unesena — preporučuje se učitavanje dokumenta u modulu *Podaci · Poslovna politika*.");
        }

        sb.AppendLine();
        sb.AppendLine("## 3. Pregled ključnih pozicija Bilansa stanja");
        sb.AppendLine($"- **Ukupna aktiva:** {bs.TotalAssets:N2} {bs.Currency}");
        sb.AppendLine($"- **Ukupna pasiva:** {bs.TotalLiabilitiesAndEquity:N2} {bs.Currency}");
        sb.AppendLine($"- **Ravnoteža:** {(bs.IsStatementBalanced ? "Potvrđena (Aktiva = Pasiva)" : $"Razlika {bs.BalanceDifference:N2} {bs.Currency}")}");
        sb.AppendLine();
        sb.AppendLine("## 4. Pregled rezultata poslovanja (Bilans uspjeha)");
        var rev = bu.Lines.FirstOrDefault(l => l.AopCode == "201")?.CurrentAmount ?? 0m;
        var exp = bu.Lines.FirstOrDefault(l => l.AopCode == "204")?.CurrentAmount ?? 0m;
        var ebit = bu.Lines.FirstOrDefault(l => l.AopCode == "211")?.CurrentAmount ?? 0m;
        var netP = bu.Lines.FirstOrDefault(l => l.AopCode == "218")?.CurrentAmount ?? 0m;
        var netL = bu.Lines.FirstOrDefault(l => l.AopCode == "219")?.CurrentAmount ?? 0m;
        sb.AppendLine($"- **Poslovni prihodi:** {rev:N2} {bs.Currency}");
        sb.AppendLine($"- **Poslovni rashodi:** {exp:N2} {bs.Currency}");
        sb.AppendLine($"- **Poslovni rezultat (EBIT):** {ebit:N2} {bs.Currency}");
        sb.AppendLine($"- **Neto rezultat perioda:** {(netP > 0 ? $"Dobitak {netP:N2}" : $"Gubitak {netL:N2}")} {bs.Currency}");
        sb.AppendLine();
        sb.AppendLine("## 5. Novčani tokovi i promjene na kapitalu");
        sb.AppendLine($"- **Operativni novčani tok:** {cf.OperatingCashFlow:N2} {bs.Currency}");
        sb.AppendLine($"- **Investicijski novčani tok:** {cf.InvestingCashFlow:N2} {bs.Currency}");
        sb.AppendLine($"- **Finansijski novčani tok:** {cf.FinancingCashFlow:N2} {bs.Currency}");
        sb.AppendLine($"- **Gotovina na kraju perioda:** {cf.ClosingCashBalance:N2} {bs.Currency} ({(cf.IsCashReconciled ? "usklađeno sa Bilansom stanja" : $"odstupanje {cf.ReconciliationDifference:N2}")})");
        sb.AppendLine($"- **Ukupan kapital na kraju perioda:** {eq.ClosingTotalEquity:N2} {bs.Currency} (početno stanje: {eq.OpeningTotalEquity:N2} {bs.Currency})");

        return sb.ToString();
    }

    private static FinancialNotesDto ToNotesDto(FinancialNotesDraft n) => new(
        n.Id, n.TenantId, n.FiscalPeriodId, n.FiscalPeriod.DisplayLabel,
        n.Version, n.MarkdownContent, n.Status, n.CreatedAt, n.UpdatedAt);
}
