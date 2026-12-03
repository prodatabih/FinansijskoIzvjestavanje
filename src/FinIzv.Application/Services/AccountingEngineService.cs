using System.Text.Json;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record AccountContributionDto(
    string AccountCode,
    string AccountName,
    decimal CurrentAmount,
    decimal CompareAmount);

public sealed record ComputedStatementLineDto(
    string AopCode,
    string Label,
    string Section,
    int IndentLevel,
    SchemaLineType LineType,
    string? FormulaExpression,
    decimal CurrentAmount,
    decimal? CompareAmount,
    decimal? ChangeAmount,
    decimal? ChangePercent,
    IReadOnlyList<AccountContributionDto> Accounts);

public sealed record FinancialStatementResult(
    Guid TenantId,
    string TenantName,
    string TenantJib,
    Jurisdiction Jurisdiction,
    string Currency,
    Guid FiscalPeriodId,
    string PeriodLabel,
    Guid? CompareFiscalPeriodId,
    string? ComparePeriodLabel,
    Guid SchemaId,
    string SchemaCode,
    string SchemaName,
    StatementType StatementType,
    bool IsTrialBalanceBalanced,
    bool IsStatementBalanced,
    decimal? TotalAssets,
    decimal? TotalLiabilitiesAndEquity,
    decimal? BalanceDifference,
    decimal? ComputedNetProfitCarryOver,
    int UnmappedAccountsCount,
    IReadOnlyList<UnmappedAccountDto> UnmappedAccounts,
    IReadOnlyList<ComputedStatementLineDto> Lines,
    DateTimeOffset ComputedAt);

public sealed record ReportSnapshotDto(
    Guid Id,
    Guid TenantId,
    Guid FiscalPeriodId,
    string PeriodLabel,
    Guid? CompareFiscalPeriodId,
    Guid SchemaId,
    StatementType StatementType,
    int Version,
    ReportSnapshotStatus Status,
    bool IsBalanced,
    int UnmappedAccountsCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FinalizedAt);

public sealed record GenerateSnapshotRequest(
    Guid TenantId,
    Guid FiscalPeriodId,
    StatementType StatementType,
    Guid? CompareFiscalPeriodId = null);

/// <summary>
/// Deterministički obračun finansijskih izvještaja (Bilans stanja i Bilans uspjeha) bez AI matematike.
/// Svaka AOP pozicija je u potpunosti sljediva do pojedinačnih konta bruto bilansa.
/// </summary>
public sealed class AccountingEngineService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    SchemaAndMappingService schemaService,
    IStatementExporter exporter,
    IPhase2Exporter phase2Exporter,
    IAuditService audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<FinancialStatementResult> ComputeStatementAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        StatementType statementType,
        Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (statementType is not (StatementType.BalanceSheet or StatementType.IncomeStatement))
            throw DomainException.Validation("STATEMENT_NOT_SUPPORTED_YET",
                "U trenutnoj fazi podržani su deterministički obračuni za Bilans stanja i Bilans uspjeha.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        FiscalPeriod? comparePeriod = null;
        if (compareFiscalPeriodId.HasValue)
        {
            comparePeriod = await db.FiscalPeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == compareFiscalPeriodId.Value && p.TenantId == tenantId, ct)
                ?? throw DomainException.NotFound("COMPARE_PERIOD_NOT_FOUND", "Uporedni fiskalni period nije pronađen.");
            if (allowedYear.HasValue && comparePeriod.Year != allowedYear.Value)
                throw DomainException.NotFound("COMPARE_PERIOD_NOT_FOUND", "Uporedni fiskalni period nije pronađen.");
        }

        var effectiveJurisdiction = await schemaService.ResolveEffectiveJurisdictionAsync(tenant.Jurisdiction, ct);
        var schema = await db.ReportSchemas.AsNoTracking()
            .FirstOrDefaultAsync(s => s.IsActive && s.Jurisdiction == effectiveJurisdiction && s.StatementType == statementType, ct)
            ?? throw DomainException.NotFound("SCHEMA_NOT_FOUND",
                $"Aktivna AOP šema za {effectiveJurisdiction} ({statementType}) nije pronađena.");

        var schemaLines = await db.ReportSchemaLines.AsNoTracking()
            .Where(l => l.SchemaId == schema.Id)
            .OrderBy(l => l.SortOrder)
            .ToListAsync(ct);

        var currentImport = await db.TrialBalanceImports.AsNoTracking()
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion, ct)
            ?? throw DomainException.PreconditionFailed("NO_TRIAL_BALANCE",
                $"Za period {period.DisplayLabel} nije uvezen bruto bilans.");

        var currentLines = await db.TrialBalanceLines.AsNoTracking()
            .Where(l => l.ImportId == currentImport.Id)
            .ToListAsync(ct);

        List<TrialBalanceLine>? compareLines = null;
        if (comparePeriod is not null)
        {
            var cmpImport = await db.TrialBalanceImports.AsNoTracking()
                .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == comparePeriod.Id && i.IsActiveVersion, ct);
            if (cmpImport is not null)
            {
                compareLines = await db.TrialBalanceLines.AsNoTracking()
                    .Where(l => l.ImportId == cmpImport.Id)
                    .ToListAsync(ct);
            }
        }

        var approvedMappings = await db.AccountMappings.AsNoTracking()
            .Where(m => m.SchemaId == schema.Id &&
                        m.Status == AccountMappingStatus.Approved &&
                        (m.TenantId == null || m.TenantId == tenantId))
            .ToListAsync(ct);

        // Za Bilans stanja izračunaj tekući neto rezultat iz nezatvorenih klasa 5/6/7 (ako postoje)
        decimal? currentNetCarryOver = null;
        decimal? compareNetCarryOver = null;
        if (statementType == StatementType.BalanceSheet)
        {
            currentNetCarryOver = await ComputeIncomeStatementNetProfitAsync(tenantId, effectiveJurisdiction, currentLines, ct);
            if (compareLines is not null)
                compareNetCarryOver = await ComputeIncomeStatementNetProfitAsync(tenantId, effectiveJurisdiction, compareLines, ct);
        }

        var (currentValues, currentBreakdown) = EvaluateSchema(schemaLines, currentLines, approvedMappings, tenantId, currentNetCarryOver);
        Dictionary<string, decimal>? compareValues = null;
        Dictionary<string, List<(string Code, string Name, decimal Amount)>>? compareBreakdown = null;

        if (compareLines is not null)
        {
            (compareValues, compareBreakdown) = EvaluateSchema(schemaLines, compareLines, approvedMappings, tenantId, compareNetCarryOver);
        }

        // Izračunaj nemapirana konta sa saldom ≠ 0 preko BS + BU šema
        var unmapped = await schemaService.GetUnmappedAccountsAsync(tenantId, fiscalPeriodId, ct);

        var computedLines = new List<ComputedStatementLineDto>(schemaLines.Count);
        foreach (var sl in schemaLines)
        {
            var cur = currentValues.GetValueOrDefault(sl.AopCode);
            decimal? cmp = compareValues is not null ? compareValues.GetValueOrDefault(sl.AopCode) : null;
            decimal? diff = cmp.HasValue ? Math.Round(cur - cmp.Value, 2) : null;
            decimal? pct = cmp.HasValue && cmp.Value != 0m
                ? Math.Round((cur - cmp.Value) / Math.Abs(cmp.Value) * 100m, 2)
                : null;

            var mergedAccounts = MergeBreakdowns(
                currentBreakdown.GetValueOrDefault(sl.AopCode),
                compareBreakdown?.GetValueOrDefault(sl.AopCode));

            computedLines.Add(new ComputedStatementLineDto(
                sl.AopCode, sl.Label, sl.Section, sl.IndentLevel, sl.LineType,
                sl.FormulaExpression, cur, cmp, diff, pct, mergedAccounts));
        }

        // Provjera ravnoteže Bilansa stanja (Aktiva == Pasiva)
        decimal? totalAssets = null;
        decimal? totalLiabEq = null;
        decimal? balanceDiff = null;
        var isStatementBalanced = currentImport.IsBalanced;

        if (statementType == StatementType.BalanceSheet)
        {
            var assetsTotalLine = schemaLines.LastOrDefault(l => l.Section == "AKTIVA" && l.LineType == SchemaLineType.Total);
            var pasivaTotalLine = schemaLines.LastOrDefault(l => l.Section == "PASIVA" && l.LineType == SchemaLineType.Total);
            if (assetsTotalLine is not null && pasivaTotalLine is not null)
            {
                totalAssets = currentValues.GetValueOrDefault(assetsTotalLine.AopCode);
                totalLiabEq = currentValues.GetValueOrDefault(pasivaTotalLine.AopCode);
                balanceDiff = Math.Round(totalAssets.Value - totalLiabEq.Value, 2);
                isStatementBalanced = currentImport.IsBalanced && balanceDiff == 0m;
            }
        }

        return new FinancialStatementResult(
            tenant.Id, tenant.Name, tenant.TaxIdJib, tenant.Jurisdiction, tenant.Currency,
            period.Id, period.DisplayLabel,
            comparePeriod?.Id, comparePeriod?.DisplayLabel,
            schema.Id, schema.Code, schema.Name, statementType,
            currentImport.IsBalanced, isStatementBalanced,
            totalAssets, totalLiabEq, balanceDiff, currentNetCarryOver,
            unmapped.Count, unmapped, computedLines, DateTimeOffset.UtcNow);
    }

    public async Task<IReadOnlyList<ReportSnapshotDto>> ListSnapshotsAsync(
        Guid tenantId,
        Guid? fiscalPeriodId = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var query = db.ReportSnapshots.AsNoTracking()
            .Include(s => s.FiscalPeriod)
            .Where(s => s.TenantId == tenantId);

        if (fiscalPeriodId.HasValue)
            query = query.Where(s => s.FiscalPeriodId == fiscalPeriodId.Value);

        var items = await query
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(ct);

        return items.Select(ToSnapshotDto).ToList();
    }

    public async Task<ReportSnapshotDto> CreateDraftSnapshotAsync(
        GenerateSnapshotRequest request,
        CancellationToken ct = default)
    {
        var computed = await ComputeStatementAsync(
            request.TenantId, request.FiscalPeriodId, request.StatementType, request.CompareFiscalPeriodId, ct);

        var lastVersion = await db.ReportSnapshots
            .Where(s => s.TenantId == request.TenantId &&
                        s.FiscalPeriodId == request.FiscalPeriodId &&
                        s.StatementType == request.StatementType)
            .MaxAsync(s => (int?)s.Version, ct) ?? 0;

        var snapshot = new ReportSnapshot
        {
            TenantId = request.TenantId,
            FiscalPeriodId = request.FiscalPeriodId,
            CompareFiscalPeriodId = request.CompareFiscalPeriodId,
            SchemaId = computed.SchemaId,
            StatementType = request.StatementType,
            Version = lastVersion + 1,
            Status = ReportSnapshotStatus.Draft,
            IsBalanced = computed.IsStatementBalanced,
            UnmappedAccountsCount = computed.UnmappedAccountsCount,
            DataJson = JsonSerializer.Serialize(computed, JsonOpts),
            CreatedByUserId = currentUser.UserId ?? Guid.Empty,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.ReportSnapshots.Add(snapshot);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("ReportSnapshot", snapshot.Id.ToString(), "DraftCreated", request.TenantId,
            changes: new { snapshot.StatementType, snapshot.Version, snapshot.IsBalanced, snapshot.UnmappedAccountsCount }, ct: ct);

        snapshot.FiscalPeriod = new FiscalPeriod { Year = 0, Month = 0 };
        var periodLabel = computed.PeriodLabel;
        return new ReportSnapshotDto(
            snapshot.Id, snapshot.TenantId, snapshot.FiscalPeriodId, periodLabel,
            snapshot.CompareFiscalPeriodId, snapshot.SchemaId, snapshot.StatementType,
            snapshot.Version, snapshot.Status, snapshot.IsBalanced, snapshot.UnmappedAccountsCount,
            snapshot.CreatedAt, snapshot.FinalizedAt);
    }

    public async Task<ReportSnapshotDto> FinalizeSnapshotAsync(Guid snapshotId, CancellationToken ct = default)
    {
        var snapshot = await db.ReportSnapshots
            .Include(s => s.FiscalPeriod)
            .FirstOrDefaultAsync(s => s.Id == snapshotId, ct)
            ?? throw DomainException.NotFound("SNAPSHOT_NOT_FOUND", "Izvještaj nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(snapshot.TenantId, ct))
            throw DomainException.NotFound("SNAPSHOT_NOT_FOUND", "Izvještaj nije pronađen.");

        if (snapshot.Status == ReportSnapshotStatus.Finalized)
            return ToSnapshotDto(snapshot);

        // Ponovni deterministički obračun da finalizacija garantuje aktuelnu tačnost
        var fresh = await ComputeStatementAsync(
            snapshot.TenantId, snapshot.FiscalPeriodId, snapshot.StatementType, snapshot.CompareFiscalPeriodId, ct);

        // Specifikacija 4.2: Blokiraj finalizaciju ako postoje nemapirana konta ili neravnoteža!
        if (!fresh.IsTrialBalanceBalanced)
            throw DomainException.PreconditionFailed("TRIAL_BALANCE_UNBALANCED",
                "Finalizacija nije dozvoljena jer bruto bilans nije u matematičkoj ravnoteži.");

        if (fresh.UnmappedAccountsCount > 0)
            throw DomainException.PreconditionFailed("UNMAPPED_ACCOUNTS_EXIST",
                $"Finalizacija je blokirana jer postoji {fresh.UnmappedAccountsCount} nemapiranih konta sa saldom različitim od nule. Mapirajte sva konta prije finalizacije.");

        if (!fresh.IsStatementBalanced)
            throw DomainException.PreconditionFailed("BALANCE_SHEET_UNBALANCED",
                $"Finalizacija je blokirana jer Bilans stanja nije u ravnoteži (Aktiva {fresh.TotalAssets:N2} ≠ Pasiva {fresh.TotalLiabilitiesAndEquity:N2}, razlika {fresh.BalanceDifference:N2}).");

        snapshot.Status = ReportSnapshotStatus.Finalized;
        snapshot.IsBalanced = fresh.IsStatementBalanced;
        snapshot.UnmappedAccountsCount = 0;
        snapshot.DataJson = JsonSerializer.Serialize(fresh, JsonOpts);
        snapshot.ApprovedByUserId = currentUser.UserId;
        snapshot.FinalizedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("ReportSnapshot", snapshot.Id.ToString(), "Finalized", snapshot.TenantId,
            changes: new { snapshot.StatementType, snapshot.Version, period = snapshot.FiscalPeriod.DisplayLabel }, ct: ct);

        return ToSnapshotDto(snapshot);
    }

    public async Task<(byte[] Bytes, string FileName, string ContentType)> ExportSnapshotAsync(
        Guid snapshotId,
        string format,
        CancellationToken ct = default)
    {
        var snapshot = await db.ReportSnapshots.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == snapshotId, ct)
            ?? throw DomainException.NotFound("SNAPSHOT_NOT_FOUND", "Izvještaj nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(snapshot.TenantId, ct))
            throw DomainException.NotFound("SNAPSHOT_NOT_FOUND", "Izvještaj nije pronađen.");

        var statement = JsonSerializer.Deserialize<FinancialStatementResult>(snapshot.DataJson, JsonOpts)
            ?? throw DomainException.Validation("SNAPSHOT_CORRUPT", "Podaci izvještaja nisu čitljivi.");

        var statusLabel = snapshot.Status == ReportSnapshotStatus.Finalized ? "FINALIZOVAN" : "NACRT";
        var safeCode = statement.SchemaCode.ToLowerInvariant();
        var safePeriod = statement.PeriodLabel.Replace(" ", "_").Replace("(", "").Replace(")", "");

        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = exporter.ExportXlsx(statement, statusLabel);
            return (bytes, $"{safeCode}_{safePeriod}_v{snapshot.Version}.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }

        if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = exporter.ExportPdf(statement, statusLabel);
            return (bytes, $"{safeCode}_{safePeriod}_v{snapshot.Version}.pdf", "application/pdf");
        }

        if (string.Equals(format, "xml", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = phase2Exporter.ExportAgencyXml(statement, statusLabel);
            return (bytes, $"{safeCode}_{safePeriod}_v{snapshot.Version}.xml", "application/xml; charset=utf-8");
        }

        if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = phase2Exporter.ExportAgencyJson(statement, statusLabel);
            return (bytes, $"{safeCode}_{safePeriod}_v{snapshot.Version}.json", "application/json; charset=utf-8");
        }

        throw DomainException.Validation("EXPORT_FORMAT_INVALID", "Podržani formati izvoza su 'xlsx', 'pdf', 'xml' i 'json'.");
    }

    private async Task<decimal> ComputeIncomeStatementNetProfitAsync(
        Guid tenantId,
        Jurisdiction jurisdiction,
        IReadOnlyList<TrialBalanceLine> lines,
        CancellationToken ct)
    {
        var buSchema = await db.ReportSchemas.AsNoTracking()
            .FirstOrDefaultAsync(s => s.IsActive && s.Jurisdiction == jurisdiction && s.StatementType == StatementType.IncomeStatement, ct);

        if (buSchema is null)
            return 0m;

        var buLines = await db.ReportSchemaLines.AsNoTracking()
            .Where(l => l.SchemaId == buSchema.Id)
            .OrderBy(l => l.SortOrder)
            .ToListAsync(ct);

        var buMappings = await db.AccountMappings.AsNoTracking()
            .Where(m => m.SchemaId == buSchema.Id &&
                        m.Status == AccountMappingStatus.Approved &&
                        (m.TenantId == null || m.TenantId == tenantId))
            .ToListAsync(ct);

        var (values, _) = EvaluateSchema(buLines, lines, buMappings, tenantId, null);

        var netProfitLine = buLines.FirstOrDefault(l => l.Section == "NETO_DOBIT");
        var netLossLine = buLines.FirstOrDefault(l => l.Section == "NETO_GUBITAK");

        var profit = netProfitLine is not null ? values.GetValueOrDefault(netProfitLine.AopCode) : 0m;
        var loss = netLossLine is not null ? values.GetValueOrDefault(netLossLine.AopCode) : 0m;

        return Math.Round(profit - loss, 2);
    }

    private static (
        Dictionary<string, decimal> Values,
        Dictionary<string, List<(string Code, string Name, decimal Amount)>> Breakdown) EvaluateSchema(
        IReadOnlyList<ReportSchemaLine> schemaLines,
        IReadOnlyList<TrialBalanceLine> tbLines,
        IReadOnlyList<AccountMapping> approvedMappings,
        Guid tenantId,
        decimal? netProfitCarryOver)
    {
        var values = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var breakdown = new Dictionary<string, List<(string Code, string Name, decimal Amount)>>(StringComparer.OrdinalIgnoreCase);
        var lineById = schemaLines.ToDictionary(l => l.Id);

        foreach (var sl in schemaLines)
        {
            values[sl.AopCode] = 0m;
            breakdown[sl.AopCode] = [];
        }

        // 1. Determinističko sabiranje detaljnih pozicija po mapiranim kontima
        foreach (var tb in tbLines)
        {
            if (tb.CloseDebit == 0m && tb.CloseCredit == 0m)
                continue;

            var match = AccountPatternMatcher.Match(tb.AccountCode, approvedMappings, tenantId);
            if (match is null || !lineById.TryGetValue(match.SchemaLineId, out var targetLine))
                continue;

            var amount = targetLine.SignConvention switch
            {
                SignConvention.NetDebitMinusCredit => tb.CloseDebit - tb.CloseCredit,
                SignConvention.NetCreditMinusDebit => tb.CloseCredit - tb.CloseDebit,
                SignConvention.DebitOnly => tb.CloseDebit,
                SignConvention.CreditOnly => tb.CloseCredit,
                _ => tb.CloseDebit - tb.CloseCredit
            };

            amount = Math.Round(amount, 2);
            if (amount == 0m) continue;

            values[targetLine.AopCode] = Math.Round(values[targetLine.AopCode] + amount, 2);
            breakdown[targetLine.AopCode].Add((tb.AccountCode, tb.AccountName, amount));
        }

        // 2. Evaluacija formula za Subtotal/Total i specijalne pozicije (@NET_PROFIT) u redoslijedu šeme
        var orderedAopCodes = schemaLines.Select(l => l.AopCode).ToList();
        var specials = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["@NET_PROFIT"] = netProfitCarryOver ?? 0m
        };

        // Dva prolaza osiguravaju ispravnost i kad formula referencira AOP poziciju koja je ispod nje u šemi
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var sl in schemaLines)
            {
                if (string.IsNullOrWhiteSpace(sl.FormulaExpression))
                    continue;

                values[sl.AopCode] = FormulaEvaluator.Evaluate(
                    sl.FormulaExpression, values, orderedAopCodes, specials);
            }
        }

        return (values, breakdown);
    }

    private static IReadOnlyList<AccountContributionDto> MergeBreakdowns(
        List<(string Code, string Name, decimal Amount)>? current,
        List<(string Code, string Name, decimal Amount)>? compare)
    {
        var map = new Dictionary<string, (string Name, decimal Cur, decimal Cmp)>(StringComparer.OrdinalIgnoreCase);

        if (current is not null)
        {
            foreach (var (code, name, amt) in current)
            {
                if (map.TryGetValue(code, out var ex))
                    map[code] = (ex.Name, ex.Cur + amt, ex.Cmp);
                else
                    map[code] = (name, amt, 0m);
            }
        }

        if (compare is not null)
        {
            foreach (var (code, name, amt) in compare)
            {
                if (map.TryGetValue(code, out var ex))
                    map[code] = (ex.Name, ex.Cur, ex.Cmp + amt);
                else
                    map[code] = (name, 0m, amt);
            }
        }

        return map
            .OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .Select(k => new AccountContributionDto(k.Key, k.Value.Name, k.Value.Cur, k.Value.Cmp))
            .ToList();
    }

    private static ReportSnapshotDto ToSnapshotDto(ReportSnapshot s) => new(
        s.Id, s.TenantId, s.FiscalPeriodId, s.FiscalPeriod.DisplayLabel,
        s.CompareFiscalPeriodId, s.SchemaId, s.StatementType, s.Version,
        s.Status, s.IsBalanced, s.UnmappedAccountsCount, s.CreatedAt, s.FinalizedAt);
}
