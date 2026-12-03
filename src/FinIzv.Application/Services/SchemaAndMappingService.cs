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
    IAiClient aiClient,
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
            if (!AccountPatternMatcher.IsStatutoryFinancialAccount(line.AccountCode))
                continue;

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

    /// <summary>
    /// Pametno mapiranje (Human-in-the-Loop): za sva nemapirana konta sa saldom ≠ 0 generiše prijedloge
    /// sa procjenom pouzdanosti i obrazloženjem (Status = Suggested), dok računovođa jednim klikom potvrđuje.
    /// </summary>
    public async Task<IReadOnlyList<AccountMappingDto>> SuggestMappingsAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        var unmapped = await GetUnmappedAccountsAsync(tenantId, fiscalPeriodId, ct);
        if (unmapped.Count == 0)
            return [];

        var tenant = await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == tenantId, ct);
        var jur = await ResolveEffectiveJurisdictionAsync(tenant.Jurisdiction, ct);

        var schemas = await db.ReportSchemas.AsNoTracking()
            .Include(s => s.Lines)
            .Where(s => s.IsActive && s.Jurisdiction == jur &&
                        (s.StatementType == StatementType.BalanceSheet || s.StatementType == StatementType.IncomeStatement))
            .ToListAsync(ct);

        var bsSchema = schemas.FirstOrDefault(s => s.StatementType == StatementType.BalanceSheet);
        var buSchema = schemas.FirstOrDefault(s => s.StatementType == StatementType.IncomeStatement);
        if (bsSchema is null || buSchema is null)
            return [];

        var created = new List<AccountMapping>();
        foreach (var acc in unmapped)
        {
            var (targetSchema, targetLine, confidence, rationale) = await ProposeLineForAccountAsync(acc, bsSchema, buSchema, ct);
            if (targetLine is null) continue;

            var existing = await db.AccountMappings
                .Include(m => m.SchemaLine)
                .FirstOrDefaultAsync(m => m.TenantId == tenantId && m.SchemaId == targetSchema.Id && m.AccountPattern == acc.AccountCode, ct);

            if (existing is not null)
                continue;

            var suggestion = new AccountMapping
            {
                TenantId = tenantId,
                SchemaId = targetSchema.Id,
                SchemaLineId = targetLine.Id,
                SchemaLine = targetLine,
                AccountPattern = acc.AccountCode,
                Status = AccountMappingStatus.Suggested,
                AiConfidence = confidence,
                AiRationale = rationale
            };

            db.AccountMappings.Add(suggestion);
            created.Add(suggestion);
        }

        if (created.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            await audit.LogAsync("AccountMapping", fiscalPeriodId.ToString(), "AiSuggestionsCreated", tenantId,
                changes: new { count = created.Count }, ct: ct);
        }

        return created.Select(ToMappingDto).ToList();
    }

    private async Task<(ReportSchema Schema, ReportSchemaLine? Line, decimal Confidence, string Rationale)> ProposeLineForAccountAsync(
        UnmappedAccountDto acc,
        ReportSchema bsSchema,
        ReportSchema buSchema,
        CancellationToken ct)
    {
        var lowerName = (acc.AccountName ?? string.Empty).ToLowerInvariant();
        var code = acc.AccountCode.Trim();

        // Ako je konfigurisan stvarni LLM, konsultuj ga za prijedlog AOP koda (i dalje isključivo Human-in-the-Loop!)
        if (!string.Equals(aiClient.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var detailOptions = bsSchema.Lines.Concat(buSchema.Lines)
                    .Where(l => l.LineType == SchemaLineType.Detail)
                    .Select(l => $"{l.AopCode}: {l.Label} ({l.Section})")
                    .ToList();
                var sys = "Predloži najprikladniji AOP kod iz dostavljene liste za nemapirani konto. Vrati samo JSON: {\"aop\":\"014\",\"confidence\":0.85,\"rationale\":\"kratko obrazloženje na bosanskom\"}.";
                var usr = $"Konto: {code} ({acc.AccountName}), Saldo D: {acc.CloseDebit}, Saldo P: {acc.CloseCredit}.\nOpcije:\n{string.Join('\n', detailOptions)}";
                var resp = await aiClient.CompleteAsync(sys, usr, ct);
                var cleaned = resp.Trim().Trim('`');
                if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase)) cleaned = cleaned[4..].Trim();
                using var doc = System.Text.Json.JsonDocument.Parse(cleaned);
                var aop = doc.RootElement.GetProperty("aop").GetString();
                var conf = doc.RootElement.TryGetProperty("confidence", out var cProp) ? cProp.GetDecimal() : 0.80m;
                var rat = doc.RootElement.TryGetProperty("rationale", out var rProp) ? rProp.GetString() ?? "" : "AI prijedlog na osnovu naziva konta.";

                var bsHit = bsSchema.Lines.FirstOrDefault(l => l.LineType == SchemaLineType.Detail && l.AopCode == aop);
                if (bsHit is not null) return (bsSchema, bsHit, conf, rat);
                var buHit = buSchema.Lines.FirstOrDefault(l => l.LineType == SchemaLineType.Detail && l.AopCode == aop);
                if (buHit is not null) return (buSchema, buHit, conf, rat);
            }
            catch
            {
                // Fallback na determinističku klasifikaciju po klasi i nazivu
            }
        }

        // Deterministički semantički prijedlog po klasi/nazivu/strani salda
        if (lowerName.Contains("prihod") || code.StartsWith('6'))
        {
            var line = buSchema.Lines.FirstOrDefault(l => l.AopCode == "214") ?? buSchema.Lines.FirstOrDefault(l => l.LineType == SchemaLineType.Detail);
            return (buSchema, line, 0.78m, "Konto po nazivu/klasi odgovara ostalim prihodima (Bilans uspjeha).");
        }
        if (lowerName.Contains("troš") || lowerName.Contains("tros") || lowerName.Contains("rashod") || code.StartsWith('5'))
        {
            var line = buSchema.Lines.FirstOrDefault(l => l.AopCode == "215") ?? buSchema.Lines.FirstOrDefault(l => l.LineType == SchemaLineType.Detail);
            return (buSchema, line, 0.78m, "Konto po nazivu/klasi odgovara ostalim rashodima (Bilans uspjeha).");
        }
        if (lowerName.Contains("obavez") || lowerName.Contains("kredit") || acc.CloseCredit > acc.CloseDebit)
        {
            var line = bsSchema.Lines.FirstOrDefault(l => l.AopCode == "115") ?? bsSchema.Lines.FirstOrDefault(l => l.Section == "PASIVA" && l.LineType == SchemaLineType.Detail);
            return (bsSchema, line, 0.72m, "Potražni saldo ukazuje na pasivnu poziciju / vremenska razgraničenja (Pasiva).");
        }

        var defaultAsset = bsSchema.Lines.LastOrDefault(l => l.Section == "AKTIVA" && l.LineType == SchemaLineType.Detail);
        return (bsSchema, defaultAsset, 0.72m, "Dugovni saldo ukazuje na aktivnu poziciju / aktivna vremenska razgraničenja (Aktiva).");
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
