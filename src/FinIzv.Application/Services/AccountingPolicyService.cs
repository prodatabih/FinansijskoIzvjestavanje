using System.Text.Json;
using System.Text.RegularExpressions;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record DepreciationRuleDto(string AssetGroup, string Method, decimal AnnualRatePct);

public sealed record PolicyRulesProfile(
    IReadOnlyList<DepreciationRuleDto> DepreciationRules,
    string InventoryValuationMethod,
    string RevenueRecognitionPolicy,
    decimal? MaterialityThresholdBam,
    IReadOnlyList<string> SpecificAccountRules);

public sealed record AccountingPolicyDto(
    Guid Id,
    Guid TenantId,
    int FiscalYear,
    int Version,
    string? FileName,
    string RawText,
    PolicyRulesProfile ExtractedRules,
    PolicyStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ApprovedAt);

public sealed record SaveAccountingPolicyRequest(
    Guid TenantId,
    int FiscalYear,
    string RawText,
    PolicyRulesProfile? ExtractedRules = null,
    string? FileName = null);

/// <summary>
/// Upravljanje poslovnim i računovodstvenim politikama klijenta uz AI ekstrakciju strukturiranih pravila.
/// </summary>
public sealed partial class AccountingPolicyService(
    IAppDbContext db,
    ICurrentUser currentUser,
    ITenantScopeService tenantScope,
    IDocumentTextExtractor textExtractor,
    IAiClient aiClient,
    IAuditService audit)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<IReadOnlyList<AccountingPolicyDto>> ListAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var items = await db.AccountingPolicies.AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderByDescending(p => p.FiscalYear)
            .ThenByDescending(p => p.Version)
            .ToListAsync(ct);

        return items.Select(ToDto).ToList();
    }

    public async Task<AccountingPolicyDto?> GetActiveForYearAsync(Guid tenantId, int fiscalYear, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var item = await db.AccountingPolicies.AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.FiscalYear == fiscalYear)
            .OrderByDescending(p => p.Status == PolicyStatus.Approved)
            .ThenByDescending(p => p.Version)
            .FirstOrDefaultAsync(ct);

        return item is null ? null : ToDto(item);
    }

    public async Task<AccountingPolicyDto> UploadDocumentAsync(
        Guid tenantId,
        int fiscalYear,
        Stream fileStream,
        string fileName,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var rawText = textExtractor.ExtractText(fileStream, fileName);
        if (string.IsNullOrWhiteSpace(rawText))
            throw DomainException.Validation("POLICY_EMPTY_TEXT", "Iz dokumenta nije bilo moguće izvući tekst poslovne politike.");

        return await SaveDraftAsync(new SaveAccountingPolicyRequest(tenantId, fiscalYear, rawText, null, fileName), ct);
    }

    public async Task<AccountingPolicyDto> SaveDraftAsync(SaveAccountingPolicyRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (request.FiscalYear is < 2000 or > 2100)
            throw DomainException.Validation("POLICY_YEAR_INVALID", "Fiskalna godina mora biti između 2000 i 2100.");

        if (string.IsNullOrWhiteSpace(request.RawText) || request.RawText.Trim().Length < 10)
            throw DomainException.Validation("POLICY_TEXT_SHORT", "Tekst poslovne politike mora imati najmanje 10 znakova.");

        var rules = request.ExtractedRules ?? await ExtractRulesAsync(request.RawText, ct);

        var lastVersion = await db.AccountingPolicies
            .Where(p => p.TenantId == request.TenantId && p.FiscalYear == request.FiscalYear)
            .MaxAsync(p => (int?)p.Version, ct) ?? 0;

        var entity = new AccountingPolicy
        {
            TenantId = request.TenantId,
            FiscalYear = request.FiscalYear,
            Version = lastVersion + 1,
            FileName = request.FileName,
            RawText = request.RawText.Trim(),
            ExtractedRulesJson = JsonSerializer.Serialize(rules, JsonOpts),
            Status = PolicyStatus.Draft,
            CreatedByUserId = currentUser.UserId ?? Guid.Empty,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.AccountingPolicies.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AccountingPolicy", entity.Id.ToString(), "DraftSaved", request.TenantId,
            changes: new { entity.FiscalYear, entity.Version, entity.FileName }, ct: ct);

        return ToDto(entity);
    }

    public async Task<AccountingPolicyDto> ApproveAsync(Guid policyId, CancellationToken ct = default)
    {
        var entity = await db.AccountingPolicies.FirstOrDefaultAsync(p => p.Id == policyId, ct)
            ?? throw DomainException.NotFound("POLICY_NOT_FOUND", "Poslovna politika nije pronađena.");

        if (!await tenantScope.CanAccessTenantAsync(entity.TenantId, ct))
            throw DomainException.NotFound("POLICY_NOT_FOUND", "Poslovna politika nije pronađena.");

        entity.Status = PolicyStatus.Approved;
        entity.ApprovedByUserId = currentUser.UserId;
        entity.ApprovedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AccountingPolicy", entity.Id.ToString(), "Approved", entity.TenantId,
            changes: new { entity.FiscalYear, entity.Version }, ct: ct);

        return ToDto(entity);
    }

    private async Task<PolicyRulesProfile> ExtractRulesAsync(string rawText, CancellationToken ct)
    {
        // Ako je konfigurisan stvarni LLM provajder, traži strukturirani JSON profil
        if (!string.Equals(aiClient.ProviderName, "Mock", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                const string sys = """
                    Izvuci ključna računovodstvena pravila iz teksta poslovne politike i vrati ISKLJUČIVO validan JSON bez markdown oznaka u obliku:
                    {"depreciationRules":[{"assetGroup":"string","method":"linearna","annualRatePct":15}],"inventoryValuationMethod":"FIFO ili prosječna ponderisana cijena","revenueRecognitionPolicy":"string","materialityThresholdBam":5000,"specificAccountRules":["string"]}
                    """;
                var resp = await aiClient.CompleteAsync(sys, rawText.Length > 12000 ? rawText[..12000] : rawText, ct);
                var cleaned = resp.Trim().Trim('`');
                if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
                    cleaned = cleaned[4..].Trim();

                var parsed = JsonSerializer.Deserialize<PolicyRulesProfile>(cleaned, JsonOpts);
                if (parsed is not null)
                    return parsed;
            }
            catch
            {
                // Fallback na determinističku ekstrakciju ako LLM ne vrati čist JSON
            }
        }

        return ExtractRulesHeuristically(rawText);
    }

    /// <summary>
    /// Deterministička ekstrakcija ključnih pravila iz teksta (koristi se u Mock modu i kao siguran fallback).
    /// </summary>
    public static PolicyRulesProfile ExtractRulesHeuristically(string rawText)
    {
        var lower = rawText.ToLowerInvariant();
        var depRules = new List<DepreciationRuleDto>();

        if (lower.Contains("građevin") || lower.Contains("gradevin") || lower.Contains("objekt"))
            depRules.Add(new DepreciationRuleDto("Građevinski objekti", "Linearna", FindRateNear(rawText, ["građevin", "gradevin", "objekt"], 5m)));
        if (lower.Contains("oprem"))
            depRules.Add(new DepreciationRuleDto("Postrojenja i oprema", "Linearna", FindRateNear(rawText, ["oprem"], 15m)));
        if (lower.Contains("računar") || lower.Contains("racunar") || lower.Contains("softver") || lower.Contains("it"))
            depRules.Add(new DepreciationRuleDto("Računarska oprema i softver", "Linearna", FindRateNear(rawText, ["računar", "racunar", "softver"], 25m)));
        if (lower.Contains("vozil"))
            depRules.Add(new DepreciationRuleDto("Transportna sredstva", "Linearna", FindRateNear(rawText, ["vozil"], 20m)));

        if (depRules.Count == 0)
            depRules.Add(new DepreciationRuleDto("Stalna sredstva (opšte)", "Linearna", 10m));

        var inventory = lower.Contains("fifo")
            ? "FIFO metoda"
            : lower.Contains("ponderis") || lower.Contains("prosječn") || lower.Contains("prosjecn")
                ? "Prosječna ponderisana cijena"
                : "Prosječna ponderisana cijena (podrazumijevano)";

        var revenue = lower.Contains("msfi 15") || lower.Contains("ifrs 15")
            ? "Priznavanje prihoda u skladu sa MSFI 15 u trenutku prenosa kontrole nad robom/uslugom."
            : "Priznavanje prihoda na osnovu fakturisane realizacije i obračunskog načela (MRS 18 / MSFI 15).";

        decimal? materiality = null;
        var matMatch = MaterialityRegex().Match(rawText);
        if (matMatch.Success)
        {
            var numStr = matMatch.Groups[1].Value.Replace(".", "").Replace(",", ".");
            if (decimal.TryParse(numStr, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var mVal))
                materiality = mVal;
        }

        var specific = new List<string>();
        if (lower.Contains("avans"))
            specific.Add("Primljeni i dati avansi se analitički razdvajaju od redovnih kupaca i dobavljača na dan bilansa.");
        if (lower.Contains("subvencij") || lower.Contains("donacij"))
            specific.Add("Državne subvencije i donacije priznaju se sistematski u skladu sa MRS 20.");
        if (lower.Contains("rezervisanj"))
            specific.Add("Dugoročna rezervisanja i ispravke vrijednosti potraživanja vrše se na osnovu starosne strukture.");

        return new PolicyRulesProfile(depRules, inventory, revenue, materiality, specific);
    }

    private static decimal FindRateNear(string text, string[] keywords, decimal defaultRate)
    {
        var lower = text.ToLowerInvariant();
        foreach (var kw in keywords)
        {
            var idx = lower.IndexOf(kw, StringComparison.Ordinal);
            if (idx < 0) continue;
            var slice = text.Substring(idx, Math.Min(80, text.Length - idx));
            var m = PercentRegex().Match(slice);
            if (m.Success && decimal.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var rate))
                return rate;
        }
        return defaultRate;
    }

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*%")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"materijalnost[^\d]{0,40}(\d[\d.,]*)", RegexOptions.IgnoreCase)]
    private static partial Regex MaterialityRegex();

    private static AccountingPolicyDto ToDto(AccountingPolicy p)
    {
        PolicyRulesProfile rules;
        try
        {
            rules = JsonSerializer.Deserialize<PolicyRulesProfile>(p.ExtractedRulesJson, JsonOpts)
                    ?? ExtractRulesHeuristically(p.RawText);
        }
        catch
        {
            rules = ExtractRulesHeuristically(p.RawText);
        }

        return new AccountingPolicyDto(
            p.Id, p.TenantId, p.FiscalYear, p.Version, p.FileName,
            p.RawText, rules, p.Status, p.CreatedAt, p.ApprovedAt);
    }
}
