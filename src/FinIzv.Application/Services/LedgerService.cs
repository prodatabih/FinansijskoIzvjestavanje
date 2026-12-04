using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record LedgerEntryDto(
    Guid Id,
    string AccountCode,
    DateOnly PostingDate,
    DateOnly? DocumentDate,
    DateOnly? DueDate,
    string DocumentNumber,
    string? PartnerId,
    string? PartnerName,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    string? CostCenter = null,
    string? ProfitCenter = null,
    string? ProjectCode = null);

public sealed record LedgerImportSummaryDto(
    Guid TenantId,
    Guid FiscalPeriodId,
    string FileName,
    int ImportedCount,
    decimal TotalDebit,
    decimal TotalCredit,
    int DistinctAccounts,
    int DistinctPartners);

public sealed record ImportLedgerRowsRequest(
    Guid TenantId,
    Guid FiscalPeriodId,
    string FileName,
    bool ReplaceExisting,
    IReadOnlyList<ParsedLedgerRow> Rows);

public sealed record AgingPartnerRowDto(
    string PartnerName,
    decimal Bucket0To30,
    decimal Bucket31To60,
    decimal Bucket61To90,
    decimal BucketOver90,
    decimal TotalOpen);

public sealed record AgingSummaryDto(
    string Side, // "Receivables" | "Payables"
    DateOnly AsOfDate,
    decimal Total0To30,
    decimal Total31To60,
    decimal Total61To90,
    decimal TotalOver90,
    decimal GrandTotal,
    IReadOnlyList<AgingPartnerRowDto> Partners);

public sealed record TopPartnerDto(
    string PartnerName,
    string? PartnerId,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetBalance,
    int TransactionCount);

/// <summary>
/// Uvoz analitičkih kartica konta, pretraga knjiženja, deterministički aging (0–30, 31–60, 61–90, 90+) i Top 10 partnera.
/// </summary>
public sealed class LedgerService(
    IAppDbContext db,
    ITenantScopeService tenantScope,
    ILedgerFileParser fileParser,
    IAuditService audit)
{
    public async Task<LedgerImportSummaryDto> ImportFromFileAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Stream fileStream,
        string fileName,
        bool replaceExisting = true,
        CancellationToken ct = default)
    {
        var rows = fileParser.Parse(fileStream, fileName);
        return await ImportRowsAsync(new ImportLedgerRowsRequest(tenantId, fiscalPeriodId, fileName, replaceExisting, rows), ct);
    }

    public async Task<LedgerImportSummaryDto> ImportRowsAsync(ImportLedgerRowsRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == request.FiscalPeriodId && p.TenantId == request.TenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            throw DomainException.PreconditionFailed("PERIOD_LOCKED",
                $"Fiskalni period {period.DisplayLabel} je zaključan. Otključajte period prije uvoza kartica konta.");

        if (request.Rows.Count == 0)
            throw DomainException.Validation("LEDGER_EMPTY", "Fajl kartice konta ne sadrži nijedno knjiženje.");

        if (request.ReplaceExisting)
        {
            var accountCodes = request.Rows.Select(r => r.AccountCode.Trim()).Distinct().ToList();
            var existing = await db.LedgerEntries
                .Where(e => e.TenantId == request.TenantId && e.FiscalPeriodId == request.FiscalPeriodId && accountCodes.Contains(e.AccountCode))
                .ToListAsync(ct);
            if (existing.Count > 0)
                db.LedgerEntries.RemoveRange(existing);
        }

        var now = DateTimeOffset.UtcNow;
        var entities = request.Rows.Select(r => new LedgerEntry
        {
            TenantId = request.TenantId,
            FiscalPeriodId = request.FiscalPeriodId,
            AccountCode = r.AccountCode.Trim(),
            PostingDate = r.PostingDate,
            DocumentDate = r.DocumentDate,
            DueDate = r.DueDate,
            DocumentNumber = r.DocumentNumber?.Trim() ?? string.Empty,
            PartnerId = string.IsNullOrWhiteSpace(r.PartnerId) ? null : r.PartnerId.Trim(),
            PartnerName = string.IsNullOrWhiteSpace(r.PartnerName) ? null : r.PartnerName.Trim(),
            Description = r.Description?.Trim() ?? string.Empty,
            Debit = Math.Round(r.Debit, 2),
            Credit = Math.Round(r.Credit, 2),
            RunningBalance = Math.Round(r.RunningBalance, 2),
            CostCenter = string.IsNullOrWhiteSpace(r.CostCenter) ? null : r.CostCenter.Trim(),
            ProfitCenter = string.IsNullOrWhiteSpace(r.ProfitCenter) ? null : r.ProfitCenter.Trim(),
            ProjectCode = string.IsNullOrWhiteSpace(r.ProjectCode) ? null : r.ProjectCode.Trim(),
            ImportedAt = now
        }).ToList();

        db.LedgerEntries.AddRange(entities);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("LedgerEntries", request.FiscalPeriodId.ToString(), "Imported", request.TenantId,
            changes: new { request.FileName, count = entities.Count, request.ReplaceExisting }, ct: ct);

        return new LedgerImportSummaryDto(
            request.TenantId,
            request.FiscalPeriodId,
            request.FileName,
            entities.Count,
            Math.Round(entities.Sum(e => e.Debit), 2),
            Math.Round(entities.Sum(e => e.Credit), 2),
            entities.Select(e => e.AccountCode).Distinct().Count(),
            entities.Where(e => !string.IsNullOrWhiteSpace(e.PartnerName)).Select(e => e.PartnerName!).Distinct().Count());
    }

    public async Task<IReadOnlyList<LedgerEntryDto>> QueryEntriesAsync(
        Guid tenantId,
        Guid? fiscalPeriodId = null,
        string? accountCode = null,
        DateOnly? dateFrom = null,
        DateOnly? dateTo = null,
        string? partner = null,
        int limit = 500,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        var clamped = Math.Clamp(limit, 1, 500);
        var query = db.LedgerEntries.AsNoTracking().Where(e => e.TenantId == tenantId);

        if (allowedYear.HasValue)
        {
            var allowedPeriodIds = await db.FiscalPeriods.AsNoTracking()
                .Where(p => p.TenantId == tenantId && p.Year == allowedYear.Value)
                .Select(p => p.Id)
                .ToListAsync(ct);

            if (fiscalPeriodId.HasValue && !allowedPeriodIds.Contains(fiscalPeriodId.Value))
                throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

            query = query.Where(e => allowedPeriodIds.Contains(e.FiscalPeriodId));
        }

        if (fiscalPeriodId.HasValue)
            query = query.Where(e => e.FiscalPeriodId == fiscalPeriodId.Value);

        if (!string.IsNullOrWhiteSpace(accountCode))
        {
            var pref = accountCode.Trim();
            query = query.Where(e => e.AccountCode.StartsWith(pref));
        }

        if (dateFrom.HasValue)
            query = query.Where(e => e.PostingDate >= dateFrom.Value);

        if (dateTo.HasValue)
            query = query.Where(e => e.PostingDate <= dateTo.Value);

        if (!string.IsNullOrWhiteSpace(partner))
        {
            var term = partner.Trim().ToLower();
            query = query.Where(e => e.PartnerName != null && e.PartnerName.ToLower().Contains(term));
        }

        return await query
            .OrderByDescending(e => e.PostingDate)
            .ThenBy(e => e.AccountCode)
            .Take(clamped)
            .Select(e => new LedgerEntryDto(
                e.Id, e.AccountCode, e.PostingDate, e.DocumentDate, e.DueDate,
                e.DocumentNumber, e.PartnerId, e.PartnerName, e.Description,
                e.Debit, e.Credit, e.RunningBalance, e.CostCenter, e.ProfitCenter, e.ProjectCode))
            .ToListAsync(ct);
    }

    public async Task<AgingSummaryDto> ComputeAgingAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string side = "Receivables",
        DateOnly? asOfDate = null,
        CancellationToken ct = default)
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

        var isReceivables = !string.Equals(side, "Payables", StringComparison.OrdinalIgnoreCase);
        var prefixes = GetPartnerAccountPrefixes(tenant.Jurisdiction, isReceivables);

        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.FiscalPeriodId == fiscalPeriodId)
            .ToListAsync(ct);

        var filtered = entries.Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.Ordinal))).ToList();
        var refDate = asOfDate ?? DefaultAsOfDate(period);

        return ComputeAgingPure(filtered, isReceivables, refDate);
    }

    public async Task<IReadOnlyList<TopPartnerDto>> GetTopPartnersAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string side = "Customers",
        int top = 10,
        CancellationToken ct = default)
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

        var isCustomers = !string.Equals(side, "Suppliers", StringComparison.OrdinalIgnoreCase);
        var prefixes = GetPartnerAccountPrefixes(tenant.Jurisdiction, isCustomers);

        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.FiscalPeriodId == fiscalPeriodId)
            .ToListAsync(ct);

        var filtered = entries
            .Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.Ordinal)))
            .Where(e => !string.IsNullOrWhiteSpace(e.PartnerName));

        return filtered
            .GroupBy(e => e.PartnerName!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var td = Math.Round(g.Sum(x => x.Debit), 2);
                var tc = Math.Round(g.Sum(x => x.Credit), 2);
                var net = isCustomers ? Math.Round(td - tc, 2) : Math.Round(tc - td, 2);
                return new TopPartnerDto(g.Key, g.First().PartnerId, td, tc, net, g.Count());
            })
            .OrderByDescending(x => isCustomers ? x.TotalDebit : x.TotalCredit)
            .Take(Math.Clamp(top, 1, 50))
            .ToList();
    }

    public static AgingSummaryDto ComputeAgingPure(IReadOnlyList<LedgerEntry> entries, bool isReceivables, DateOnly asOfDate)
    {
        var partnerRows = new List<AgingPartnerRowDto>();

        foreach (var group in entries.GroupBy(e => string.IsNullOrWhiteSpace(e.PartnerName) ? "Nepoznat partner" : e.PartnerName.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            // FIFO raspored uplata na najstarije fakture za deterministički aging
            var invoices = group
                .Select(e => new { Amount = isReceivables ? e.Debit : e.Credit, RefDate = e.DueDate ?? e.PostingDate })
                .Where(x => x.Amount > 0m)
                .OrderBy(x => x.RefDate)
                .ToList();

            var totalPayments = group.Sum(e => isReceivables ? e.Credit : e.Debit);

            decimal b0 = 0m, b31 = 0m, b61 = 0m, b90 = 0m;
            var remainingPayment = totalPayments;

            foreach (var inv in invoices)
            {
                var open = inv.Amount;
                if (remainingPayment > 0m)
                {
                    var applied = Math.Min(open, remainingPayment);
                    open -= applied;
                    remainingPayment -= applied;
                }

                if (open <= 0m) continue;

                var ageDays = Math.Max(0, asOfDate.DayNumber - inv.RefDate.DayNumber);
                if (ageDays <= 30) b0 += open;
                else if (ageDays <= 60) b31 += open;
                else if (ageDays <= 90) b61 += open;
                else b90 += open;
            }

            var totalOpen = Math.Round(b0 + b31 + b61 + b90, 2);
            if (totalOpen > 0m)
            {
                partnerRows.Add(new AgingPartnerRowDto(
                    group.Key, Math.Round(b0, 2), Math.Round(b31, 2), Math.Round(b61, 2), Math.Round(b90, 2), totalOpen));
            }
        }

        partnerRows = partnerRows.OrderByDescending(p => p.TotalOpen).ToList();

        return new AgingSummaryDto(
            isReceivables ? "Receivables" : "Payables",
            asOfDate,
            Math.Round(partnerRows.Sum(p => p.Bucket0To30), 2),
            Math.Round(partnerRows.Sum(p => p.Bucket31To60), 2),
            Math.Round(partnerRows.Sum(p => p.Bucket61To90), 2),
            Math.Round(partnerRows.Sum(p => p.BucketOver90), 2),
            Math.Round(partnerRows.Sum(p => p.TotalOpen), 2),
            partnerRows);
    }

    internal static string[] GetPartnerAccountPrefixes(Jurisdiction jurisdiction, bool isReceivables)
    {
        if (!isReceivables)
            return ["43"]; // Dobavljači u FBiH (432*) i RS (43*)

        return jurisdiction == Jurisdiction.RS
            ? ["20"] // Kupci u RS
            : ["21"]; // Kupci u FBiH i Brčkom
    }

    internal static string[] GetCashAccountPrefixes(Jurisdiction jurisdiction) =>
        jurisdiction == Jurisdiction.RS ? ["24"] : ["20"];

    private static DateOnly DefaultAsOfDate(FiscalPeriod period) =>
        period.Month == 0
            ? new DateOnly(period.Year, 12, 31)
            : new DateOnly(period.Year, period.Month, DateTime.DaysInMonth(period.Year, period.Month));
}
