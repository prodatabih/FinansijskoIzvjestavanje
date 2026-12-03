using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record TrialBalanceLineDto(
    Guid Id,
    string AccountCode,
    string AccountName,
    decimal OpenDebit,
    decimal OpenCredit,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal CloseDebit,
    decimal CloseCredit);

public sealed record TrialBalanceImportSummaryDto(
    Guid Id,
    Guid TenantId,
    Guid FiscalPeriodId,
    string PeriodLabel,
    TrialBalanceImportMode ImportMode,
    string FileName,
    DateTimeOffset ImportedAt,
    bool IsBalanced,
    ValidationStatus ValidationStatus,
    decimal TotalOpenDebit,
    decimal TotalOpenCredit,
    decimal TotalPeriodDebit,
    decimal TotalPeriodCredit,
    decimal TotalCloseDebit,
    decimal TotalCloseCredit,
    bool IsActiveVersion,
    int LineCount,
    IReadOnlyList<TrialBalanceValidationIssue> Issues);

public sealed record ActiveTrialBalanceDto(
    TrialBalanceImportSummaryDto? Import,
    IReadOnlyList<TrialBalanceLineDto> Lines);

public sealed record ImportTrialBalanceRowsRequest(
    Guid TenantId,
    Guid FiscalPeriodId,
    string FileName,
    TrialBalanceImportMode ImportMode,
    IReadOnlyList<ParsedTrialBalanceRow> Rows);

/// <summary>
/// Uvoz, deterministička validacija i pregled bruto bilansa (zaključnog lista).
/// </summary>
public sealed class TrialBalanceService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    ITrialBalanceFileParser fileParser,
    IAuditService audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<TrialBalanceImportSummaryDto> ImportFromFileAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Stream fileStream,
        string fileName,
        Guid? templateId,
        TrialBalanceImportMode importMode,
        CancellationToken ct = default)
    {
        TrialBalanceColumnMap? colMap = null;
        var delimiter = ";";
        var hasHeader = true;
        var decSep = ",";

        if (templateId.HasValue)
        {
            var template = await db.ImportTemplates.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == templateId.Value, ct)
                ?? throw DomainException.NotFound("TEMPLATE_NOT_FOUND", "Odabrani ERP šablon uvoza nije pronađen.");

            colMap = ImportTemplateService.DeserializeMap(template.ColumnMappingJson);
            delimiter = template.Delimiter;
            hasHeader = template.HasHeaderRow;
            decSep = template.DecimalSeparator;
        }

        var rows = fileParser.Parse(fileStream, fileName, colMap, delimiter, hasHeader, decSep);

        return await ImportRowsInternalAsync(tenantId, fiscalPeriodId, fileName, templateId, importMode, rows, ct);
    }

    public Task<TrialBalanceImportSummaryDto> ImportRowsAsync(
        ImportTrialBalanceRowsRequest request,
        CancellationToken ct = default)
    {
        return ImportRowsInternalAsync(
            request.TenantId,
            request.FiscalPeriodId,
            string.IsNullOrWhiteSpace(request.FileName) ? "rucni-unos.json" : request.FileName.Trim(),
            null,
            request.ImportMode,
            request.Rows,
            ct);
    }

    private async Task<TrialBalanceImportSummaryDto> ImportRowsInternalAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string fileName,
        Guid? templateId,
        TrialBalanceImportMode importMode,
        IReadOnlyList<ParsedTrialBalanceRow> rows,
        CancellationToken ct)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            throw DomainException.PreconditionFailed("PERIOD_LOCKED",
                $"Fiskalni period {period.DisplayLabel} je zaključan. Otključajte period prije novog uvoza.");

        var validation = TrialBalanceValidator.Validate(rows, tenant.Jurisdiction);

        // Deaktiviraj prethodne verzije bruto bilansa za ovaj period
        var previousActive = await db.TrialBalanceImports
            .Where(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion)
            .ToListAsync(ct);

        foreach (var prev in previousActive)
            prev.IsActiveVersion = false;

        var import = new TrialBalanceImport
        {
            TenantId = tenantId,
            FiscalPeriodId = fiscalPeriodId,
            TemplateId = templateId,
            ImportMode = importMode,
            FileName = fileName,
            ImportedByUserId = currentUser.UserId ?? Guid.Empty,
            ImportedAt = DateTimeOffset.UtcNow,
            IsBalanced = validation.IsBalanced,
            TotalOpenDebit = validation.TotalOpenDebit,
            TotalOpenCredit = validation.TotalOpenCredit,
            TotalPeriodDebit = validation.TotalPeriodDebit,
            TotalPeriodCredit = validation.TotalPeriodCredit,
            TotalCloseDebit = validation.TotalCloseDebit,
            TotalCloseCredit = validation.TotalCloseCredit,
            ValidationStatus = validation.Status,
            ValidationIssuesJson = JsonSerializer.Serialize(validation.Issues, JsonOpts),
            IsActiveVersion = true
        };

        foreach (var row in rows)
        {
            import.Lines.Add(new TrialBalanceLine
            {
                ImportId = import.Id,
                TenantId = tenantId,
                FiscalPeriodId = fiscalPeriodId,
                AccountCode = row.AccountCode.Trim(),
                AccountName = row.AccountName.Trim(),
                OpenDebit = Math.Round(row.OpenDebit, 2),
                OpenCredit = Math.Round(row.OpenCredit, 2),
                PeriodDebit = Math.Round(row.PeriodDebit, 2),
                PeriodCredit = Math.Round(row.PeriodCredit, 2),
                CloseDebit = Math.Round(row.CloseDebit, 2),
                CloseCredit = Math.Round(row.CloseCredit, 2)
            });
        }

        db.TrialBalanceImports.Add(import);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("TrialBalanceImport", import.Id.ToString(), "Imported", tenantId,
            changes: new
            {
                period = period.DisplayLabel,
                import.FileName,
                lines = rows.Count,
                import.IsBalanced,
                import.ValidationStatus
            }, ct: ct);

        return ToSummaryDto(import, period.DisplayLabel, rows.Count, validation.Issues);
    }

    public async Task<ActiveTrialBalanceDto> GetActiveAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string? accountPrefix = null,
        bool includeZeroBalances = true,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var activeImport = await db.TrialBalanceImports.AsNoTracking()
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion, ct);

        if (activeImport is null)
            return new ActiveTrialBalanceDto(null, []);

        var lineQuery = db.TrialBalanceLines.AsNoTracking()
            .Where(l => l.ImportId == activeImport.Id);

        var totalLineCount = await lineQuery.CountAsync(ct);

        if (!string.IsNullOrWhiteSpace(accountPrefix))
        {
            var pref = accountPrefix.Trim();
            lineQuery = lineQuery.Where(l => l.AccountCode.StartsWith(pref));
        }

        if (!includeZeroBalances)
        {
            lineQuery = lineQuery.Where(l => l.CloseDebit != 0m || l.CloseCredit != 0m);
        }

        var lines = await lineQuery
            .OrderBy(l => l.AccountCode)
            .Select(l => new TrialBalanceLineDto(
                l.Id, l.AccountCode, l.AccountName,
                l.OpenDebit, l.OpenCredit, l.PeriodDebit, l.PeriodCredit, l.CloseDebit, l.CloseCredit))
            .ToListAsync(ct);

        var issues = DeserializeIssues(activeImport.ValidationIssuesJson);
        var summary = ToSummaryDto(activeImport, period.DisplayLabel, totalLineCount, issues);

        return new ActiveTrialBalanceDto(summary, lines);
    }

    public async Task<IReadOnlyList<TrialBalanceImportSummaryDto>> ListImportsAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var imports = await db.TrialBalanceImports.AsNoTracking()
            .Where(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId)
            .OrderByDescending(i => i.ImportedAt)
            .ToListAsync(ct);

        var counts = await db.TrialBalanceLines.AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.FiscalPeriodId == fiscalPeriodId)
            .GroupBy(l => l.ImportId)
            .Select(g => new { ImportId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ImportId, x => x.Count, ct);

        return imports.Select(i => ToSummaryDto(
            i,
            period.DisplayLabel,
            counts.GetValueOrDefault(i.Id),
            DeserializeIssues(i.ValidationIssuesJson))).ToList();
    }

    private static IReadOnlyList<TrialBalanceValidationIssue> DeserializeIssues(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<TrialBalanceValidationIssue>>(json, JsonOpts) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static TrialBalanceImportSummaryDto ToSummaryDto(
        TrialBalanceImport i,
        string periodLabel,
        int lineCount,
        IReadOnlyList<TrialBalanceValidationIssue> issues) => new(
        i.Id, i.TenantId, i.FiscalPeriodId, periodLabel, i.ImportMode, i.FileName, i.ImportedAt,
        i.IsBalanced, i.ValidationStatus,
        i.TotalOpenDebit, i.TotalOpenCredit, i.TotalPeriodDebit, i.TotalPeriodCredit,
        i.TotalCloseDebit, i.TotalCloseCredit, i.IsActiveVersion, lineCount, issues);
}
