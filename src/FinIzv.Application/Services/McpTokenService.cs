using System.Security.Cryptography;
using System.Text;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Application.Services;

public sealed record McpTokenListItemDto(
    Guid Id,
    string Name,
    string TokenPrefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt,
    string Status);

public sealed record CreatedMcpTokenDto(
    Guid Id,
    string Name,
    string PlaintextToken,
    string TokenPrefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

public sealed record McpCallLogDto(
    Guid Id,
    DateTimeOffset CalledAt,
    string UserEmail,
    string? TokenName,
    string ToolName,
    string ArgumentsJson,
    int DurationMs,
    int RowCount,
    string Outcome,
    string? CorrelationId);

/// <summary>
/// Upravljanje ličnim MCP tokenima (256-bitni, prefiks finizvmcp_, SHA-256 u bazi, rok 90 dana, max 10 aktivnih).
/// </summary>
public sealed class McpTokenService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IAuditService audit)
{
    public const string TokenPrefixMarker = "finizvmcp_";
    public const int MaxActiveTokensPerUser = 10;
    public const int TokenLifetimeDays = 90;

    public async Task<IReadOnlyList<McpTokenListItemDto>> ListMyTokensAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw DomainException.Forbidden();
        var now = DateTimeOffset.UtcNow;

        var tokens = await db.McpTokens
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        return tokens.Select(t => new McpTokenListItemDto(
            t.Id,
            t.Name,
            t.TokenPrefix,
            t.CreatedAt,
            t.ExpiresAt,
            t.LastUsedAt,
            t.RevokedAt,
            ResolveStatus(t, now))).ToList();
    }

    public async Task<CreatedMcpTokenDto> CreateTokenAsync(string name, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw DomainException.Forbidden();
        var cleanName = name?.Trim() ?? string.Empty;

        if (cleanName.Length is < 2 or > 100)
            throw DomainException.Validation("TOKEN_NAME_INVALID", "Unesite naziv mjesta gdje se token koristi (2–100 znakova).");

        var now = DateTimeOffset.UtcNow;
        var activeCount = await db.McpTokens.CountAsync(
            t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now, ct);

        if (activeCount >= MaxActiveTokensPerUser)
            throw DomainException.Conflict("TOKEN_LIMIT_REACHED",
                $"Možete imati najviše {MaxActiveTokensPerUser} aktivnih tokena. Opozovite neki stari token prije pravljenja novog.");

        // 256 bita slučajnog (32 bajta) kodirano kao URL-sigurni base64
        var randomBytes = RandomNumberGenerator.GetBytes(32);
        var secret = Convert.ToBase64String(randomBytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var plaintext = $"{TokenPrefixMarker}{secret}";
        var hash = ComputeSha256Hex(plaintext);
        var visiblePrefix = plaintext[..Math.Min(16, plaintext.Length)];

        var entity = new McpToken
        {
            UserId = userId,
            Name = cleanName,
            TokenPrefix = visiblePrefix,
            TokenHash = hash,
            CreatedAt = now,
            ExpiresAt = now.AddDays(TokenLifetimeDays)
        };

        db.McpTokens.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("McpToken", entity.Id.ToString(), "Created",
            changes: new { entity.Name, entity.TokenPrefix, entity.ExpiresAt }, ct: ct);

        return new CreatedMcpTokenDto(
            entity.Id,
            entity.Name,
            plaintext,
            entity.TokenPrefix,
            entity.CreatedAt,
            entity.ExpiresAt);
    }

    public async Task RevokeTokenAsync(Guid tokenId, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw DomainException.Forbidden();
        var canManageAll = currentUser.HasPermission(Permissions.McpTokensAllManage);

        var token = await db.McpTokens.FirstOrDefaultAsync(t => t.Id == tokenId, ct);
        if (token is null || (token.UserId != userId && !canManageAll))
            throw DomainException.NotFound("TOKEN_NOT_FOUND", "Token nije pronađen.");

        if (token.RevokedAt is not null)
            return;

        token.RevokedAt = DateTimeOffset.UtcNow;
        token.RevokedByUserId = userId;
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("McpToken", token.Id.ToString(), "Revoked",
            changes: new { token.Name, token.UserId }, ct: ct);
    }

    public async Task<IReadOnlyList<McpCallLogDto>> ListCallsAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        string? toolName = null,
        int limit = 200,
        CancellationToken ct = default)
    {
        var clampedLimit = Math.Clamp(limit, 1, 500);
        IQueryable<McpCallLog> query = db.McpCallLogs.AsNoTracking();

        if (from.HasValue)
            query = query.Where(c => c.CalledAt >= from.Value);
        if (to.HasValue)
            query = query.Where(c => c.CalledAt <= to.Value);
        if (!string.IsNullOrWhiteSpace(toolName))
        {
            var term = toolName.Trim().ToLower();
            query = query.Where(c => c.ToolName.ToLower().Contains(term));
        }

        return await query
            .OrderByDescending(c => c.CalledAt)
            .Take(clampedLimit)
            .Select(c => new McpCallLogDto(
                c.Id, c.CalledAt, c.UserEmail, c.TokenName,
                c.ToolName, c.ArgumentsJson, c.DurationMs,
                c.RowCount, c.Outcome, c.CorrelationId))
            .ToListAsync(ct);
    }

    public static string ComputeSha256Hex(string plaintextToken)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(plaintextToken));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static string ResolveStatus(McpToken token, DateTimeOffset now)
    {
        if (token.RevokedAt is not null) return "opozvan";
        if (token.ExpiresAt <= now) return "istekao";
        return "aktivan";
    }
}
