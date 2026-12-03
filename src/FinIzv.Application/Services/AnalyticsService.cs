using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record AnalyticalQueryRowDto(
    string GroupKey,
    string Label,
    string? AccountCode,
    string? PartnerName,
    DateOnly? PostingDate,
    string? DocumentNumber,
    string? Description,
    decimal Debit,
    decimal Credit,
    decimal NetAmount,
    int EntryCount);

public sealed record AnalyticalQueryResultDto(
    Guid TenantId,
    string TenantName,
    string Currency,
    string? NaturalLanguagePrompt,
    AnalyticalQueryDsl ExecutedDsl,
    string SuggestedChartType,
    string FormulaExplanation,
    IReadOnlyList<string> UsedAccounts,
    IReadOnlyList<AnalyticalQueryRowDto> Rows,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal TotalNetAmount,
    int TotalRows,
    string NarrativeSummary,
    DateTimeOffset ExecutedAt);

public sealed record SavedAnalysisDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Description,
    string NaturalLanguagePrompt,
    AnalyticalQueryDsl QueryDsl,
    string ChartType,
    bool IsSharedWithTenant,
    DateTimeOffset CreatedAt);

public sealed record SaveAnalysisRequest(
    Guid TenantId,
    string Name,
    string? Description,
    string NaturalLanguagePrompt,
    AnalyticalQueryDsl QueryDsl,
    string ChartType = "table",
    bool IsSharedWithTenant = true);

/// <summary>
/// Ad-hoc AI analitika ("Pitaj podatke"): prevodi pitanje na prirodnom jeziku u sigurni, tipizirani
/// read-only DSL i izvršava determinističke obračune isključivo nad podacima dozvoljenog klijenta.
/// </summary>
public sealed class AnalyticsService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    IAiClient aiClient,
    IAuditService audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<AnalyticalQueryResultDto> AskNaturalLanguageAsync(
        Guid tenantId,
        string question,
        Guid? fiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var cleanQuestion = question?.Trim() ?? string.Empty;
        if (cleanQuestion.Length < 3)
            throw DomainException.Validation("ANALYTICS_QUESTION_SHORT", "Unesite pitanje od najmanje 3 znaka.");

        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        AnalyticalQueryDsl? dsl = null;

        // Kada je konfigurisan stvarni LLM provajder, tražimo isključivo JSON DSL (bez računanja brojeva).
        if (!string.Equals(aiClient.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            dsl = await TryTranslateWithAiAsync(cleanQuestion, fiscalPeriodId, tenant.Jurisdiction, ct);
        }

        dsl ??= AnalyticalQueryDsl.ParseNaturalLanguageFallback(cleanQuestion, fiscalPeriodId, tenant.Jurisdiction);

        if (fiscalPeriodId.HasValue && dsl.FiscalPeriodId is null && dsl.Year is null)
            dsl = dsl with { FiscalPeriodId = fiscalPeriodId };

        return await ExecuteQueryInternalAsync(tenant, dsl, cleanQuestion, ct);
    }

    public async Task<AnalyticalQueryResultDto> ExecuteQueryAsync(
        Guid tenantId,
        AnalyticalQueryDsl dsl,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        return await ExecuteQueryInternalAsync(tenant, dsl, null, ct);
    }

    public async Task<IReadOnlyList<SavedAnalysisDto>> ListSavedAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var items = await db.SavedAnalyses.AsNoTracking()
            .Where(a => a.TenantId == tenantId && (a.IsSharedWithTenant || a.CreatedByUserId == currentUser.UserId))
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        return items.Select(ToDto).ToList();
    }

    public async Task<SavedAnalysisDto> SaveAnalysisAsync(SaveAnalysisRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 150)
            throw DomainException.Validation("ANALYSIS_NAME_INVALID", "Naziv sačuvane analize mora imati između 2 i 150 znakova.");

        var normalizedDsl = (request.QueryDsl ?? new AnalyticalQueryDsl()).Normalize();
        var chartType = string.Equals(request.ChartType, "bar", StringComparison.OrdinalIgnoreCase) ? "bar" : "table";

        var entity = new SavedAnalysis
        {
            TenantId = request.TenantId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            NaturalLanguagePrompt = request.NaturalLanguagePrompt?.Trim() ?? string.Empty,
            QueryDslJson = JsonSerializer.Serialize(normalizedDsl, JsonOpts),
            ChartType = chartType,
            CreatedByUserId = currentUser.UserId ?? Guid.Empty,
            IsSharedWithTenant = request.IsSharedWithTenant,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.SavedAnalyses.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("SavedAnalysis", entity.Id.ToString(), "Created", entity.TenantId,
            changes: new { entity.Name, normalizedDsl.Dataset, normalizedDsl.GroupBy }, ct: ct);

        return ToDto(entity);
    }

    public async Task<AnalyticalQueryResultDto> RunSavedAsync(
        Guid analysisId,
        Guid? overrideFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var saved = await db.SavedAnalyses.AsNoTracking().FirstOrDefaultAsync(a => a.Id == analysisId, ct)
            ?? throw DomainException.NotFound("ANALYSIS_NOT_FOUND", "Sačuvana analiza nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(saved.TenantId, ct))
            throw DomainException.NotFound("ANALYSIS_NOT_FOUND", "Sačuvana analiza nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == saved.TenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var dsl = DeserializeDsl(saved.QueryDslJson);
        if (overrideFiscalPeriodId.HasValue)
            dsl = dsl with { FiscalPeriodId = overrideFiscalPeriodId.Value, Year = null };

        return await ExecuteQueryInternalAsync(tenant, dsl, saved.NaturalLanguagePrompt, ct);
    }

    public async Task DeleteSavedAsync(Guid analysisId, CancellationToken ct = default)
    {
        var saved = await db.SavedAnalyses.FirstOrDefaultAsync(a => a.Id == analysisId, ct)
            ?? throw DomainException.NotFound("ANALYSIS_NOT_FOUND", "Sačuvana analiza nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(saved.TenantId, ct))
            throw DomainException.NotFound("ANALYSIS_NOT_FOUND", "Sačuvana analiza nije pronađena.");

        db.SavedAnalyses.Remove(saved);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("SavedAnalysis", saved.Id.ToString(), "Deleted", saved.TenantId,
            changes: new { saved.Name }, ct: ct);
    }

    private async Task<AnalyticalQueryResultDto> ExecuteQueryInternalAsync(
        Tenant tenant,
        AnalyticalQueryDsl rawDsl,
        string? naturalLanguagePrompt,
        CancellationToken ct)
    {
        var dsl = rawDsl.Normalize();
        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenant.Id, ct);

        // Odredi dozvoljene fiskalne periode za ovog klijenta (uz poštovanje AllowedFiscalYear za revizore)
        var periodsQuery = db.FiscalPeriods.AsNoTracking().Where(p => p.TenantId == tenant.Id);
        if (allowedYear.HasValue)
            periodsQuery = periodsQuery.Where(p => p.Year == allowedYear.Value);
        if (dsl.Year.HasValue)
            periodsQuery = periodsQuery.Where(p => p.Year == dsl.Year.Value);
        if (dsl.FiscalPeriodId.HasValue)
            periodsQuery = periodsQuery.Where(p => p.Id == dsl.FiscalPeriodId.Value);

        var periods = await periodsQuery.ToListAsync(ct);
        if (dsl.FiscalPeriodId.HasValue && periods.Count == 0)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var periodMap = periods.ToDictionary(p => p.Id, p => p);
        var periodIds = periods.Select(p => p.Id).ToList();

        List<AnalyticalQueryRowDto> rows;
        List<string> usedAccounts;

        if (dsl.Dataset == "ledger")
        {
            (rows, usedAccounts) = await ExecuteLedgerQueryAsync(tenant.Id, periodIds, periodMap, dsl, ct);
        }
        else
        {
            (rows, usedAccounts) = await ExecuteTrialBalanceQueryAsync(tenant.Id, periodIds, periodMap, dsl, ct);
        }

        // Sortiranje i limit (deterministički)
        rows = ApplySortingAndLimit(rows, dsl);

        var totalDebit = Math.Round(rows.Sum(r => r.Debit), 2);
        var totalCredit = Math.Round(rows.Sum(r => r.Credit), 2);
        var totalNet = Math.Round(rows.Sum(r => r.NetAmount), 2);

        var chartType = dsl.GroupBy is "month" or "partner" or "account_class" or "period" ? "bar" : "table";
        var explanation = BuildFormulaExplanation(dsl, periodMap.Values);
        var narrative = BuildNarrativeSummary(tenant, dsl, rows, totalDebit, totalCredit, totalNet);

        return new AnalyticalQueryResultDto(
            TenantId: tenant.Id,
            TenantName: tenant.Name,
            Currency: tenant.Currency,
            NaturalLanguagePrompt: naturalLanguagePrompt,
            ExecutedDsl: dsl,
            SuggestedChartType: chartType,
            FormulaExplanation: explanation,
            UsedAccounts: usedAccounts,
            Rows: rows,
            TotalDebit: totalDebit,
            TotalCredit: totalCredit,
            TotalNetAmount: totalNet,
            TotalRows: rows.Count,
            NarrativeSummary: narrative,
            ExecutedAt: DateTimeOffset.UtcNow);
    }

    private async Task<(List<AnalyticalQueryRowDto> Rows, List<string> UsedAccounts)> ExecuteTrialBalanceQueryAsync(
        Guid tenantId,
        List<Guid> periodIds,
        Dictionary<Guid, FiscalPeriod> periodMap,
        AnalyticalQueryDsl dsl,
        CancellationToken ct)
    {
        if (periodIds.Count == 0)
            return ([], []);

        var activeImportIds = await db.TrialBalanceImports.AsNoTracking()
            .Where(i => i.TenantId == tenantId && periodIds.Contains(i.FiscalPeriodId) && i.IsActiveVersion)
            .Select(i => i.Id)
            .ToListAsync(ct);

        if (activeImportIds.Count == 0)
            return ([], []);

        var lines = await db.TrialBalanceLines.AsNoTracking()
            .Where(l => l.TenantId == tenantId && activeImportIds.Contains(l.ImportId))
            .ToListAsync(ct);

        IEnumerable<TrialBalanceLine> filtered = lines;
        if (dsl.AccountPrefixes is { Count: > 0 })
        {
            filtered = filtered.Where(l => dsl.AccountPrefixes.Any(p => l.AccountCode.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(dsl.DescriptionContains))
        {
            filtered = filtered.Where(l => l.AccountName.Contains(dsl.DescriptionContains, StringComparison.OrdinalIgnoreCase));
        }

        var filteredList = filtered.ToList();
        var usedAccounts = filteredList.Select(l => l.AccountCode).Distinct().OrderBy(c => c).Take(50).ToList();

        List<AnalyticalQueryRowDto> rows;
        switch (dsl.GroupBy)
        {
            case "account_class":
                rows = filteredList
                    .GroupBy(l => l.AccountCode.Length > 0 ? l.AccountCode[..1] : "?")
                    .Select(g =>
                    {
                        var debit = Math.Round(g.Sum(x => x.CloseDebit), 2);
                        var credit = Math.Round(g.Sum(x => x.CloseCredit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: g.Key,
                            Label: $"Klasa {g.Key} — {DescribeAccountClass(g.Key)}",
                            AccountCode: g.Key,
                            PartnerName: null,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;

            case "period":
                rows = filteredList
                    .GroupBy(l => l.FiscalPeriodId)
                    .Select(g =>
                    {
                        var label = periodMap.TryGetValue(g.Key, out var p) ? p.DisplayLabel : g.Key.ToString();
                        var debit = Math.Round(g.Sum(x => x.CloseDebit), 2);
                        var credit = Math.Round(g.Sum(x => x.CloseCredit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: label,
                            Label: label,
                            AccountCode: null,
                            PartnerName: null,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;

            case "none":
                rows = filteredList.Select(l => new AnalyticalQueryRowDto(
                    GroupKey: $"{l.AccountCode}:{l.FiscalPeriodId}",
                    Label: $"{l.AccountCode} — {l.AccountName}",
                    AccountCode: l.AccountCode,
                    PartnerName: null,
                    PostingDate: null,
                    DocumentNumber: periodMap.TryGetValue(l.FiscalPeriodId, out var p) ? p.DisplayLabel : null,
                    Description: l.AccountName,
                    Debit: Math.Round(l.CloseDebit, 2),
                    Credit: Math.Round(l.CloseCredit, 2),
                    NetAmount: Math.Round(l.CloseDebit - l.CloseCredit, 2),
                    EntryCount: 1)).ToList();
                break;

            default: // "account"
                rows = filteredList
                    .GroupBy(l => l.AccountCode)
                    .Select(g =>
                    {
                        var name = g.First().AccountName;
                        var debit = Math.Round(g.Sum(x => x.CloseDebit), 2);
                        var credit = Math.Round(g.Sum(x => x.CloseCredit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: g.Key,
                            Label: $"{g.Key} — {name}",
                            AccountCode: g.Key,
                            PartnerName: null,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: name,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;
        }

        rows = ApplyAmountThresholds(rows, dsl);
        return (rows, usedAccounts);
    }

    private async Task<(List<AnalyticalQueryRowDto> Rows, List<string> UsedAccounts)> ExecuteLedgerQueryAsync(
        Guid tenantId,
        List<Guid> periodIds,
        Dictionary<Guid, FiscalPeriod> periodMap,
        AnalyticalQueryDsl dsl,
        CancellationToken ct)
    {
        if (periodIds.Count == 0)
            return ([], []);

        var query = db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && periodIds.Contains(e.FiscalPeriodId));

        if (dsl.DateFrom.HasValue)
            query = query.Where(e => e.PostingDate >= dsl.DateFrom.Value);
        if (dsl.DateTo.HasValue)
            query = query.Where(e => e.PostingDate <= dsl.DateTo.Value);
        if (!string.IsNullOrWhiteSpace(dsl.PartnerContains))
        {
            var term = dsl.PartnerContains.ToLower();
            query = query.Where(e => e.PartnerName != null && e.PartnerName.ToLower().Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(dsl.DescriptionContains))
        {
            var term = dsl.DescriptionContains.ToLower();
            query = query.Where(e => e.Description.ToLower().Contains(term));
        }

        var entries = await query.ToListAsync(ct);
        IEnumerable<LedgerEntry> filtered = entries;
        if (dsl.AccountPrefixes is { Count: > 0 })
        {
            filtered = filtered.Where(e => dsl.AccountPrefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        }

        // Za grupisanje "none" pragove primjenjujemo po pojedinačnom knjiženju; za agregacije nakon grupisanja (ili ako je traženo na nivou stavke, filter radi dosljedno).
        var filteredList = filtered.ToList();
        if (dsl.GroupBy == "none")
        {
            if (dsl.MinAmount.HasValue)
                filteredList = filteredList.Where(e => Math.Max(Math.Abs(e.Debit), Math.Abs(e.Credit)) >= dsl.MinAmount.Value).ToList();
            if (dsl.MaxAmount.HasValue)
                filteredList = filteredList.Where(e => Math.Max(Math.Abs(e.Debit), Math.Abs(e.Credit)) <= dsl.MaxAmount.Value).ToList();
        }

        var usedAccounts = filteredList.Select(e => e.AccountCode).Distinct().OrderBy(c => c).Take(50).ToList();

        List<AnalyticalQueryRowDto> rows;
        switch (dsl.GroupBy)
        {
            case "month":
                rows = filteredList
                    .GroupBy(e => new { e.PostingDate.Year, e.PostingDate.Month })
                    .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
                    .Select(g =>
                    {
                        var key = $"{g.Key.Year:D4}-{g.Key.Month:D2}";
                        var debit = Math.Round(g.Sum(x => x.Debit), 2);
                        var credit = Math.Round(g.Sum(x => x.Credit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: key,
                            Label: $"{g.Key.Month:D2}.{g.Key.Year}.",
                            AccountCode: null,
                            PartnerName: null,
                            PostingDate: new DateOnly(g.Key.Year, g.Key.Month, 1),
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;

            case "partner":
                rows = filteredList
                    .GroupBy(e => string.IsNullOrWhiteSpace(e.PartnerName) ? "(Bez partnera)" : e.PartnerName.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g =>
                    {
                        var debit = Math.Round(g.Sum(x => x.Debit), 2);
                        var credit = Math.Round(g.Sum(x => x.Credit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: g.Key,
                            Label: g.Key,
                            AccountCode: null,
                            PartnerName: g.Key,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;

            case "account_class":
                rows = filteredList
                    .GroupBy(e => e.AccountCode.Length > 0 ? e.AccountCode[..1] : "?")
                    .Select(g =>
                    {
                        var debit = Math.Round(g.Sum(x => x.Debit), 2);
                        var credit = Math.Round(g.Sum(x => x.Credit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: g.Key,
                            Label: $"Klasa {g.Key} — {DescribeAccountClass(g.Key)}",
                            AccountCode: g.Key,
                            PartnerName: null,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;

            case "period":
                rows = filteredList
                    .GroupBy(e => e.FiscalPeriodId)
                    .Select(g =>
                    {
                        var label = periodMap.TryGetValue(g.Key, out var p) ? p.DisplayLabel : g.Key.ToString();
                        var debit = Math.Round(g.Sum(x => x.Debit), 2);
                        var credit = Math.Round(g.Sum(x => x.Credit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: label,
                            Label: label,
                            AccountCode: null,
                            PartnerName: null,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;

            case "none":
                rows = filteredList.Select(e => new AnalyticalQueryRowDto(
                    GroupKey: e.Id.ToString(),
                    Label: $"{e.AccountCode} · {e.DocumentNumber}",
                    AccountCode: e.AccountCode,
                    PartnerName: e.PartnerName,
                    PostingDate: e.PostingDate,
                    DocumentNumber: e.DocumentNumber,
                    Description: e.Description,
                    Debit: Math.Round(e.Debit, 2),
                    Credit: Math.Round(e.Credit, 2),
                    NetAmount: Math.Round(e.Debit - e.Credit, 2),
                    EntryCount: 1)).ToList();
                break;

            default: // "account"
                rows = filteredList
                    .GroupBy(e => e.AccountCode)
                    .Select(g =>
                    {
                        var debit = Math.Round(g.Sum(x => x.Debit), 2);
                        var credit = Math.Round(g.Sum(x => x.Credit), 2);
                        return new AnalyticalQueryRowDto(
                            GroupKey: g.Key,
                            Label: $"Konto {g.Key}",
                            AccountCode: g.Key,
                            PartnerName: null,
                            PostingDate: null,
                            DocumentNumber: null,
                            Description: null,
                            Debit: debit,
                            Credit: credit,
                            NetAmount: Math.Round(debit - credit, 2),
                            EntryCount: g.Count());
                    })
                    .ToList();
                break;
        }

        if (dsl.GroupBy != "none")
            rows = ApplyAmountThresholds(rows, dsl);

        return (rows, usedAccounts);
    }

    private static List<AnalyticalQueryRowDto> ApplyAmountThresholds(List<AnalyticalQueryRowDto> rows, AnalyticalQueryDsl dsl)
    {
        IEnumerable<AnalyticalQueryRowDto> q = rows;
        if (dsl.MinAmount.HasValue)
            q = q.Where(r => MetricNumericValue(r, dsl.Metric) >= dsl.MinAmount.Value);
        if (dsl.MaxAmount.HasValue)
            q = q.Where(r => MetricNumericValue(r, dsl.Metric) <= dsl.MaxAmount.Value);
        return q.ToList();
    }

    private static List<AnalyticalQueryRowDto> ApplySortingAndLimit(List<AnalyticalQueryRowDto> rows, AnalyticalQueryDsl dsl)
    {
        // Mjesečni trendovi imaju prirodan hronološki redoslijed kada nije traženo drugačije
        if (dsl.GroupBy == "month")
            return rows.OrderBy(r => r.GroupKey, StringComparer.Ordinal).Take(dsl.Limit).ToList();

        var ordered = dsl.SortDirection == "asc"
            ? rows.OrderBy(r => MetricSortValue(r, dsl.Metric)).ThenBy(r => r.GroupKey, StringComparer.Ordinal)
            : rows.OrderByDescending(r => MetricSortValue(r, dsl.Metric)).ThenBy(r => r.GroupKey, StringComparer.Ordinal);

        return ordered.Take(dsl.Limit).ToList();
    }

    private static decimal MetricNumericValue(AnalyticalQueryRowDto r, string metric) => metric switch
    {
        "debit" => Math.Abs(r.Debit),
        "credit" => Math.Abs(r.Credit),
        "count" => r.EntryCount,
        _ => Math.Max(Math.Abs(r.NetAmount), Math.Max(Math.Abs(r.Debit), Math.Abs(r.Credit)))
    };

    private static decimal MetricSortValue(AnalyticalQueryRowDto r, string metric) => metric switch
    {
        "debit" => r.Debit,
        "credit" => r.Credit,
        "net_balance" => r.NetAmount,
        "count" => r.EntryCount,
        _ => Math.Abs(r.NetAmount)
    };

    private async Task<AnalyticalQueryDsl?> TryTranslateWithAiAsync(
        string question,
        Guid? fiscalPeriodId,
        Jurisdiction jurisdiction,
        CancellationToken ct)
    {
        try
        {
            const string systemPrompt = """
                Ti si analitički prevodilac za računovodstvenu aplikaciju u Bosni i Hercegovini.
                Tvoj jedini zadatak je da korisničko pitanje prevedeš u strogi JSON objekat tipa AnalyticalQueryDsl.
                NIKADA ne izračunavaj brojeve i ne dodavaj tekst izvan JSON objekta.
                Dozvoljena polja:
                {
                  "dataset": "trial_balance" | "ledger",
                  "year": int | null,
                  "accountPrefixes": string[],
                  "partnerContains": string | null,
                  "descriptionContains": string | null,
                  "minAmount": number | null,
                  "maxAmount": number | null,
                  "groupBy": "none" | "account" | "account_class" | "month" | "partner" | "period",
                  "metric": "net_balance" | "debit" | "credit" | "abs_balance" | "count",
                  "sortDirection": "desc" | "asc",
                  "limit": int
                }
                """;

            var userPrompt = $"Jurisdikcija: {jurisdiction}. Pitanje korisnika: {question}";
            var raw = await aiClient.CompleteAsync(systemPrompt, userPrompt, ct);
            var jsonMatch = Regex.Match(raw, @"\{[\s\S]*\}");
            if (!jsonMatch.Success)
                return null;

            var parsed = JsonSerializer.Deserialize<AnalyticalQueryDsl>(jsonMatch.Value, JsonOpts);
            if (parsed is null)
                return null;

            return (parsed with { FiscalPeriodId = parsed.Year.HasValue ? null : fiscalPeriodId }).Normalize();
        }
        catch
        {
            return null;
        }
    }

    private static string BuildFormulaExplanation(AnalyticalQueryDsl dsl, IEnumerable<FiscalPeriod> periods)
    {
        var parts = new List<string>
        {
            $"Izvor: {(dsl.Dataset == "ledger" ? "Analitičke kartice konta (ledger_entries)" : "Aktivni bruto bilans (trial_balance_lines)")}"
        };

        var periodLabels = periods.Select(p => p.DisplayLabel).OrderBy(x => x).ToList();
        if (periodLabels.Count > 0)
            parts.Add($"Periodi: {string.Join(", ", periodLabels.Take(6))}{(periodLabels.Count > 6 ? "…" : string.Empty)}");

        if (dsl.AccountPrefixes is { Count: > 0 })
            parts.Add($"Prefiksi konta: {string.Join(", ", dsl.AccountPrefixes.Select(p => p + "*"))}");

        if (!string.IsNullOrWhiteSpace(dsl.PartnerContains))
            parts.Add($"Partner sadrži: „{dsl.PartnerContains}“");

        if (!string.IsNullOrWhiteSpace(dsl.DescriptionContains))
            parts.Add($"Opis sadrži: „{dsl.DescriptionContains}“");

        if (dsl.DateFrom.HasValue || dsl.DateTo.HasValue)
            parts.Add($"Datum knjiženja: {dsl.DateFrom?.ToString("dd.MM.yyyy") ?? "…"} – {dsl.DateTo?.ToString("dd.MM.yyyy") ?? "…"}");

        if (dsl.MinAmount.HasValue)
            parts.Add($"Iznos ≥ {dsl.MinAmount.Value.ToString("N2", CultureInfo.GetCultureInfo("bs-BA"))}");

        if (dsl.MaxAmount.HasValue)
            parts.Add($"Iznos ≤ {dsl.MaxAmount.Value.ToString("N2", CultureInfo.GetCultureInfo("bs-BA"))}");

        parts.Add($"Grupisanje: {dsl.GroupBy} · Metrika: {dsl.Metric} · Limit: {dsl.Limit}");
        return string.Join(" | ", parts);
    }

    private static string BuildNarrativeSummary(
        Tenant tenant,
        AnalyticalQueryDsl dsl,
        IReadOnlyList<AnalyticalQueryRowDto> rows,
        decimal totalDebit,
        decimal totalCredit,
        decimal totalNet)
    {
        var bs = CultureInfo.GetCultureInfo("bs-BA");
        if (rows.Count == 0)
            return $"Za firmu {tenant.Name} nije pronađen nijedan zapis koji odgovara zadanim kriterijima upita.";

        var top = rows[0];
        return $"Pronađeno je {rows.Count} {(rows.Count == 1 ? "stavka/grupa" : "stavki/grupa")} za firmu {tenant.Name}. " +
               $"Ukupno duguje: {totalDebit.ToString("N2", bs)} {tenant.Currency}, ukupno potražuje: {totalCredit.ToString("N2", bs)} {tenant.Currency}, " +
               $"neto saldo (D−P): {totalNet.ToString("N2", bs)} {tenant.Currency}. " +
               $"Najistaknutija stavka: {top.Label} ({top.NetAmount.ToString("N2", bs)} {tenant.Currency}).";
    }

    private static string DescribeAccountClass(string cls) => cls switch
    {
        "0" => "Stalna sredstva i nematerijalna imovina",
        "1" => "Zalihe i sredstva namijenjena prodaji",
        "2" => "Kratkoročna potraživanja, plasmani i gotovina",
        "3" => "Kapital",
        "4" => "Dugoročna rezervisanja i obaveze",
        "5" => "Rashodi",
        "6" => "Prihodi",
        "7" => "Otvaranje i zaključak konta stanja i uspjeha",
        "8" => "Vanbilansna evidencija",
        "9" => "Obračun troškova i učinaka",
        _ => "Ostalo"
    };

    private static AnalyticalQueryDsl DeserializeDsl(string json)
    {
        try
        {
            return (JsonSerializer.Deserialize<AnalyticalQueryDsl>(json, JsonOpts) ?? new AnalyticalQueryDsl()).Normalize();
        }
        catch
        {
            return new AnalyticalQueryDsl();
        }
    }

    private static SavedAnalysisDto ToDto(SavedAnalysis a) => new(
        a.Id,
        a.TenantId,
        a.Name,
        a.Description,
        a.NaturalLanguagePrompt,
        DeserializeDsl(a.QueryDslJson),
        a.ChartType,
        a.IsSharedWithTenant,
        a.CreatedAt);
}
