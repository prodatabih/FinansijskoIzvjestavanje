using System.Security.Claims;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FinIzv.Infrastructure.Security;

/// <summary>
/// Jedina fabrika claimova u aplikaciji — puni efektivne permisije i za prijavu lozinkom i za MCP token.
/// Efektivne permisije = (permisije svih rola korisnika U pojedinačne dodjele) \ pojedinačna oduzimanja.
/// </summary>
public sealed class AppUserClaimsPrincipalFactory(
    UserManager<AppUser> userManager,
    RoleManager<AppRole> roleManager,
    IOptions<IdentityOptions> optionsAccessor,
    AppDbContext db)
    : UserClaimsPrincipalFactory<AppUser, AppRole>(userManager, roleManager, optionsAccessor)
{
    public const string FullNameClaimType = "full_name";
    public const string MustChangePasswordClaimType = "must_change_password";
    public const string IsLinkedClaimType = "is_linked";
    public const string AllowedTenantClaimType = "allowed_tenant";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);

        identity.AddClaim(new Claim(FullNameClaimType, user.FullName));
        identity.AddClaim(new Claim(MustChangePasswordClaimType, user.MustChangePassword ? "true" : "false"));
        identity.AddClaim(new Claim(IsLinkedClaimType, user.IsLinkedToProfile ? "true" : "false"));

        var effectivePermissions = await ResolveEffectivePermissionsAsync(user.Id);
        foreach (var permission in effectivePermissions)
        {
            identity.AddClaim(new Claim(Permissions.ClaimType, permission));
        }

        var allowedTenants = await db.UserTenantAccesses
            .AsNoTracking()
            .Where(a => a.UserId == user.Id)
            .Select(a => a.TenantId)
            .ToListAsync();

        foreach (var tenantId in allowedTenants)
        {
            identity.AddClaim(new Claim(AllowedTenantClaimType, tenantId.ToString()));
        }

        return identity;
    }

    public async Task<IReadOnlySet<string>> ResolveEffectivePermissionsAsync(Guid userId, CancellationToken ct = default)
    {
        var roleIds = await db.UserRoles
            .AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId)
            .ToListAsync(ct);

        var rolePermissions = roleIds.Count == 0
            ? new List<string>()
            : await db.RolePermissions
                .AsNoTracking()
                .Where(rp => roleIds.Contains(rp.RoleId))
                .Select(rp => rp.Permission)
                .ToListAsync(ct);

        var overrides = await db.UserPermissionOverrides
            .AsNoTracking()
            .Where(o => o.UserId == userId)
            .ToListAsync(ct);

        var effective = new HashSet<string>(rolePermissions.Where(Permissions.Exists), StringComparer.Ordinal);

        foreach (var grant in overrides.Where(o => o.IsGrant && Permissions.Exists(o.Permission)))
            effective.Add(grant.Permission);

        // Oduzimanje uvijek pobjeđuje
        foreach (var revoke in overrides.Where(o => !o.IsGrant))
            effective.Remove(revoke.Permission);

        return effective;
    }
}
