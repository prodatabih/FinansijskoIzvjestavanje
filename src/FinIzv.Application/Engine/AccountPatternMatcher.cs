using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

/// <summary>
/// Determinističko uparivanje konta na odobreno pravilo mapiranja.
/// Prioritet: (1) Klijentsko tačno pravilo > (2) Klijentski najduži prefiks > (3) Sistemsko tačno > (4) Sistemski najduži prefiks.
/// </summary>
public static class AccountPatternMatcher
{
    public static AccountMapping? Match(
        string accountCode,
        IReadOnlyList<AccountMapping> approvedMappings,
        Guid tenantId)
    {
        var cleanCode = accountCode.Trim();
        if (string.IsNullOrEmpty(cleanCode))
            return null;

        AccountMapping? best = null;
        var bestScore = -1;

        foreach (var mapping in approvedMappings)
        {
            if (mapping.Status != AccountMappingStatus.Approved)
                continue;

            if (mapping.TenantId is not null && mapping.TenantId != tenantId)
                continue;

            var pattern = mapping.AccountPattern.Trim();
            if (string.IsNullOrEmpty(pattern))
                continue;

            var isPrefix = pattern.EndsWith('*');
            var core = isPrefix ? pattern[..^1] : pattern;

            var matched = isPrefix
                ? cleanCode.StartsWith(core, StringComparison.OrdinalIgnoreCase)
                : string.Equals(cleanCode, core, StringComparison.OrdinalIgnoreCase);

            if (!matched) continue;

            // Bodovanje: klijent (+10000), tačno podudaranje (+1000), dužina prefiksa (+core.Length)
            var score = (mapping.TenantId == tenantId ? 10_000 : 0)
                        + (!isPrefix ? 1_000 : 0)
                        + core.Length;

            if (score > bestScore)
            {
                bestScore = score;
                best = mapping;
            }
        }

        return best;
    }
}
