using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record ReportSchemaSummaryDto(
    Guid Id,
    string Code,
    string Name,
    Jurisdiction Jurisdiction,
    StatementType StatementType,
    int ValidFromYear,
    int? ValidToYear,
    int Version,
    bool IsActive);

public sealed record ReportSchemaLineDto(
    Guid Id,
    string AopCode,
    string Label,
    string Section,
    int IndentLevel,
    int SortOrder,
    SchemaLineType LineType,
    SignConvention SignConvention,
    string? FormulaExpression);

public sealed record ReportSchemaDetailDto(
    ReportSchemaSummaryDto Schema,
    IReadOnlyList<ReportSchemaLineDto> Lines);

public sealed record AccountMappingDto(
    Guid Id,
    Guid? TenantId,
    bool IsClientOverride,
    Guid SchemaId,
    Guid SchemaLineId,
    string AopCode,
    string AopLabel,
    string AccountPattern,
    AccountMappingStatus Status,
    decimal? AiConfidence,
    string? AiRationale,
    DateTimeOffset? ApprovedAt);

public sealed record UnmappedAccountDto(
    string AccountCode,
    string AccountName,
    decimal CloseDebit,
    decimal CloseCredit,
    decimal NetBalance);

public sealed record UpsertAccountMappingRequest(
    Guid TenantId,
    Guid SchemaId,
    Guid SchemaLineId,
    string AccountPattern,
    bool ApproveImmediately = true);

/// <summary>
/// Upravljanje verzionisanim AOP šemama i pravilima mapiranja konta (sistemska pravila + klijentski override).
/// </summary>
public sealed class SchemaAndMappingService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    IAuditService audit)
{
    public async Task<IReadOnlyList<ReportSchemaSummaryDto>> ListSchemasAsync(
        Jurisdiction? jurisdiction = null,
        StatementType? statementType = null,
        CancellationToken ct = default)
    {
        var query = db.ReportSchemas.AsNoTracking().Where(s => s.IsActive);
        if (jurisdiction.HasValue)
            query = query.Where(s => s.Jurisdiction == jurisdiction.Value);
        if (statementType.HasValue)
            query = query.Where(s => s.StatementType == statementType.Value);

        return await query
            .OrderBy(s => s.Jurisdiction)
            .ThenBy(s => s.StatementType)
            .ThenBy(s => s.Code)
            .Select(s => new ReportSchemaSummaryDto(
                s.Id, s.Code, s.Name, s.Jurisdiction, s.StatementType,
                s.ValidFromYear, s.ValidToYear, s.Version, s.IsActive))
            .ToListAsync(ct);
    }

    public async Task<ReportSchemaDetailDto> GetSchemaAsync(Guid schemaId, CancellationToken ct = default)
    {
        var schema = await db.ReportSchemas.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == schemaId, ct)
            ?? throw DomainException.NotFound("SCHEMA_NOT_FOUND", "AOP šema nije pronađena.");

        var lines = await db.ReportSchemaLines.AsNoTracking()
            .Where(l => l.SchemaId == schemaId)
            .OrderBy(l => l.SortOrder)
            .Select(l => new ReportSchemaLineDto(
                l.Id, l.AopCode, l.Label, l.Section, l.IndentLevel,
                l.SortOrder, l.LineType, l.SignConvention, l.FormulaExpression))
            .ToListAsync(ct);

        return new ReportSchemaDetailDto(
            new ReportSchemaSummaryDto(
                schema.Id, schema.Code, schema.Name, schema.Jurisdiction, schema.StatementType,
                schema.ValidFromYear, schema.ValidToYear, schema.Version, schema.IsActive),
            lines);
    }

    public async Task<IReadOnlyList<AccountMappingDto>> ListMappingsAsync(
        Guid tenantId,
        Guid schemaId,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var items = await db.AccountMappings.AsNoTracking()
            .Include(m => m.SchemaLine)
            .Where(m => m.SchemaId == schemaId && (m.TenantId == null || m.TenantId == tenantId))
            .OrderByDescending(m => m.TenantId != null)
            .ThenBy(m => m.AccountPattern)
            .ToListAsync(ct);

        return items.Select(ToMappingDto).ToList();
    }

    public async Task<IReadOnlyList<UnmappedAccountDto>> GetUnmappedAccountsAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var activeImport = await db.TrialBalanceImports.AsNoTracking()
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion, ct);

        if (activeImport is null)
            return [];

        var nonZeroLines = await db.TrialBalanceLines.AsNoTracking()
            .Where(l => l.ImportId == activeImport.Id && (l.CloseDebit != 0m || l.CloseCredit != 0m))
            .OrderBy(l => l.AccountCode)
            .ToListAsync(ct);

        if (nonZeroLines.Count == 0)
            return [];

        // Učitaj aktivne BS i BU šeme za entitet firme (Brčko koristi FBiH šemu ako nema vlastitu)
        var effectiveJurisdiction = await ResolveEffectiveJurisdictionAsync(tenant.Jurisdiction, ct);
        var schemaIds = await db.ReportSchemas.AsNoTracking()
            .Where(s => s.IsActive && s.Jurisdiction == effectiveJurisdiction &&
                        (s.StatementType == StatementType.BalanceSheet || s.StatementType == StatementType.IncomeStatement))
            .Select(s => s.Id)
            .ToListAsync(ct);

        var approvedMappings = await db.AccountMappings.AsNoTracking()
            .Where(m => schemaIds.Contains(m.SchemaId) &&
                        m.Status == AccountMappingStatus.Approved &&
                        (m.TenantId == null || m.TenantId == tenantId))
            .ToListAsync(ct);

        var unmapped = new List<UnmappedAccountDto>();
        foreach (var line in nonZeroLines)
        {
            var match = AccountPatternMatcher.Match(line.AccountCode, approvedMappings, tenantId);
            if (match is null)
            {
                unmapped.Add(new UnmappedAccountDto(
                    line.AccountCode,
                    line.AccountName,
                    line.CloseDebit,
                    line.CloseCredit,
                    line.CloseDebit - line.CloseCredit));
            }
        }

        return unmapped;
    }

    public async Task<AccountMappingDto> UpsertMappingAsync(
        UpsertAccountMappingRequest request,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var pattern = request.AccountPattern?.Trim() ?? string.Empty;
        if (pattern.Length is < 2 or > 15)
            throw DomainException.Validation("PATTERN_INVALID", "Šablon konta mora imati 2–15 znakova (npr. '205*' ili '2050').");

        var line = await db.ReportSchemaLines.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == request.SchemaLineId && l.SchemaId == request.SchemaId, ct)
            ?? throw DomainException.NotFound("SCHEMA_LINE_NOT_FOUND", "Odabrana AOP pozicija ne postoji u šemi.");

        if (line.LineType != SchemaLineType.Detail)
            throw DomainException.Validation("SCHEMA_LINE_NOT_DETAIL",
                $"AOP pozicija {line.AopCode} je zbirna/zaglavlje — konta se mogu mapirati samo na detaljne pozicije.");

        var existing = await db.AccountMappings
            .Include(m => m.SchemaLine)
            .FirstOrDefaultAsync(m =>
                m.TenantId == request.TenantId &&
                m.SchemaId == request.SchemaId &&
                m.AccountPattern == pattern, ct);

        if (existing is null)
        {
            existing = new AccountMapping
            {
                TenantId = request.TenantId,
                SchemaId = request.SchemaId,
                SchemaLineId = request.SchemaLineId,
                AccountPattern = pattern,
                Status = request.ApproveImmediately ? AccountMappingStatus.Approved : AccountMappingStatus.Suggested,
                ApprovedByUserId = request.ApproveImmediately ? currentUser.UserId : null,
                ApprovedAt = request.ApproveImmediately ? DateTimeOffset.UtcNow : null
            };
            db.AccountMappings.Add(existing);
        }
        else
        {
            existing.SchemaLineId = request.SchemaLineId;
            if (request.ApproveImmediately)
            {
                existing.Status = AccountMappingStatus.Approved;
                existing.ApprovedByUserId = currentUser.UserId;
                existing.ApprovedAt = DateTimeOffset.UtcNow;
            }
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AccountMapping", existing.Id.ToString(), "Upserted", request.TenantId,
            changes: new { existing.AccountPattern, line.AopCode, existing.Status }, ct: ct);

        existing.SchemaLine = line;
        return ToMappingDto(existing);
    }

    public async Task<AccountMappingDto> ApproveMappingAsync(Guid mappingId, CancellationToken ct = default)
    {
        var mapping = await db.AccountMappings
            .Include(m => m.SchemaLine)
            .FirstOrDefaultAsync(m => m.Id == mappingId, ct)
            ?? throw DomainException.NotFound("MAPPING_NOT_FOUND", "Pravilo mapiranja nije pronađeno.");

        if (mapping.TenantId.HasValue && !await tenantScope.CanAccessTenantAsync(mapping.TenantId.Value, ct))
            throw DomainException.NotFound("MAPPING_NOT_FOUND", "Pravilo mapiranja nije pronađeno.");

        mapping.Status = AccountMappingStatus.Approved;
        mapping.ApprovedByUserId = currentUser.UserId;
        mapping.ApprovedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AccountMapping", mapping.Id.ToString(), "Approved", mapping.TenantId,
            changes: new { mapping.AccountPattern, mapping.SchemaLine.AopCode }, ct: ct);

        return ToMappingDto(mapping);
    }

    public async Task<bool> DeleteMappingAsync(Guid mappingId, CancellationToken ct = default)
    {
        var mapping = await db.AccountMappings.FirstOrDefaultAsync(m => m.Id == mappingId, ct)
            ?? throw DomainException.NotFound("MAPPING_NOT_FOUND", "Pravilo mapiranja nije pronađeno.");

        if (mapping.TenantId is null)
            throw DomainException.Forbidden("SYSTEM_MAPPING_PROTECTED",
                "Sistemska pravila kontnog okvira ne mogu se obrisati — dodajte klijentsko pravilo (override) za specifičan konto.");

        if (!await tenantScope.CanAccessTenantAsync(mapping.TenantId.Value, ct))
            throw DomainException.NotFound("MAPPING_NOT_FOUND", "Pravilo mapiranja nije pronađeno.");

        db.AccountMappings.Remove(mapping);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AccountMapping", mappingId.ToString(), "Deleted", mapping.TenantId,
            changes: new { mapping.AccountPattern }, ct: ct);

        return true;
    }

    internal async Task<Jurisdiction> ResolveEffectiveJurisdictionAsync(Jurisdiction jurisdiction, CancellationToken ct)
    {
        var hasOwn = await db.ReportSchemas.AsNoTracking().AnyAsync(s => s.IsActive && s.Jurisdiction == jurisdiction, ct);
        return hasOwn ? jurisdiction : Jurisdiction.FBiH;
    }

    private static AccountMappingDto ToMappingDto(AccountMapping m) => new(
        m.Id, m.TenantId, m.TenantId is not null, m.SchemaId, m.SchemaLineId,
        m.SchemaLine.AopCode, m.SchemaLine.Label, m.AccountPattern, m.Status,
        m.AiConfidence, m.AiRationale, m.ApprovedAt);
}
