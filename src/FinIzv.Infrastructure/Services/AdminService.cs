using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Infrastructure.Services;

/// <summary>
/// Implementacija administracije korisnika, dinamičkih rola, pojedinačnih override permisija i pristupa firmama.
/// </summary>
public sealed class AdminService(
    AppDbContext db,
    UserManager<AppUser> userManager,
    RoleManager<AppRole> roleManager,
    IAuditService audit) : IAdminService
{
    public async Task<IReadOnlyList<AdminUserDto>> ListUsersAsync(CancellationToken ct = default)
    {
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Email)
            .ToListAsync(ct);

        var userRoles = await (
            from ur in db.UserRoles.AsNoTracking()
            join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            select new { ur.UserId, RoleName = r.Name ?? string.Empty })
            .ToListAsync(ct);

        var overrides = await db.UserPermissionOverrides.AsNoTracking().ToListAsync(ct);
        var accesses = await db.UserTenantAccesses.AsNoTracking()
            .Include(a => a.Tenant)
            .ToListAsync(ct);

        return users.Select(u => new AdminUserDto(
            Id: u.Id,
            Email: u.Email ?? string.Empty,
            FullName: u.FullName,
            IsActive: u.IsActive,
            MustChangePassword: u.MustChangePassword,
            CreatedAt: u.CreatedAt,
            Roles: userRoles.Where(x => x.UserId == u.Id).Select(x => x.RoleName).OrderBy(x => x).ToList(),
            PermissionOverrides: overrides.Where(o => o.UserId == u.Id)
                .OrderBy(o => o.Permission)
                .Select(o => new UserPermissionOverrideDto(o.Permission, o.IsGrant))
                .ToList(),
            TenantAccesses: accesses.Where(a => a.UserId == u.Id)
                .OrderBy(a => a.Tenant.Name)
                .Select(a => new UserTenantAccessDto(a.TenantId, a.Tenant.Name, a.Tenant.Code, a.AccessLevel, a.AllowedFiscalYear))
                .ToList(),
            MaxTenantsAllowed: u.MaxTenantsAllowed
        )).ToList();
    }

    public async Task<AdminUserDto> CreateUserAsync(CreateAdminUserRequest request, CancellationToken ct = default)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var fullName = request.FullName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw DomainException.Validation("USER_EMAIL_INVALID", "Unesite ispravnu email adresu korisnika.");
        if (fullName.Length < 2)
            throw DomainException.Validation("USER_NAME_INVALID", "Ime i prezime korisnika mora imati najmanje 2 znaka.");
        if (string.IsNullOrWhiteSpace(request.TemporaryPassword) || request.TemporaryPassword.Length < 8)
            throw DomainException.Validation("USER_PASSWORD_SHORT", "Inicijalna lozinka mora imati najmanje 8 znakova.");

        if (await userManager.FindByEmailAsync(email) is not null)
            throw DomainException.Conflict("USER_EMAIL_EXISTS", "Korisnik sa ovom email adresom već postoji.");

        var requestedRoles = (request.Roles ?? []).Select(r => r.Trim()).Where(r => r.Length > 0).Distinct().ToList();
        await ValidateRolesExistAsync(requestedRoles);
        ValidateOverrides(request.PermissionOverrides);
        await ValidateTenantsExistAsync(request.TenantAccesses, ct);

        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = fullName,
            IsActive = true,
            MustChangePassword = true,
            IsLinkedToProfile = true,
            MaxTenantsAllowed = Math.Clamp(request.MaxTenantsAllowed, 0, 1000),
            CreatedAt = DateTimeOffset.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, request.TemporaryPassword);
        if (!createResult.Succeeded)
            throw DomainException.Validation("USER_CREATE_FAILED",
                string.Join(" ", createResult.Errors.Select(e => e.Description)));

        if (requestedRoles.Count > 0)
        {
            var roleResult = await userManager.AddToRolesAsync(user, requestedRoles);
            if (!roleResult.Succeeded)
                throw DomainException.Validation("USER_ROLE_ASSIGN_FAILED",
                    string.Join(" ", roleResult.Errors.Select(e => e.Description)));
        }

        if (request.PermissionOverrides is { Count: > 0 })
        {
            foreach (var ov in request.PermissionOverrides.DistinctBy(x => x.Permission))
            {
                db.UserPermissionOverrides.Add(new UserPermissionOverride
                {
                    UserId = user.Id,
                    Permission = ov.Permission,
                    IsGrant = ov.IsGrant
                });
            }
        }

        if (request.TenantAccesses is { Count: > 0 })
        {
            foreach (var ta in request.TenantAccesses.DistinctBy(x => x.TenantId))
            {
                db.UserTenantAccesses.Add(new UserTenantAccess
                {
                    UserId = user.Id,
                    TenantId = ta.TenantId,
                    AccessLevel = ta.AccessLevel,
                    AllowedFiscalYear = ta.AllowedFiscalYear,
                    AssignedAt = DateTimeOffset.UtcNow
                });
            }
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AppUser", user.Id.ToString(), "Created",
            changes: new { user.Email, user.FullName, user.MaxTenantsAllowed, roles = requestedRoles, tenants = request.TenantAccesses?.Count ?? 0 }, ct: ct);

        return await BuildUserDtoAsync(user.Id, ct);
    }

    public async Task<AdminUserDto> UpdateUserAccessAsync(Guid userId, UpdateAdminUserAccessRequest request, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw DomainException.NotFound("USER_NOT_FOUND", "Korisnik nije pronađen.");

        var fullName = request.FullName?.Trim() ?? string.Empty;
        if (fullName.Length < 2)
            throw DomainException.Validation("USER_NAME_INVALID", "Ime i prezime korisnika mora imati najmanje 2 znaka.");

        var requestedRoles = (request.Roles ?? []).Select(r => r.Trim()).Where(r => r.Length > 0).Distinct().ToList();
        await ValidateRolesExistAsync(requestedRoles);
        ValidateOverrides(request.PermissionOverrides);
        await ValidateTenantsExistAsync(request.TenantAccesses, ct);

        user.FullName = fullName;
        user.IsActive = request.IsActive;
        if (request.MaxTenantsAllowed.HasValue)
            user.MaxTenantsAllowed = Math.Clamp(request.MaxTenantsAllowed.Value, 0, 1000);
        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
            throw DomainException.Validation("USER_UPDATE_FAILED",
                string.Join(" ", updateResult.Errors.Select(e => e.Description)));

        // Ažuriraj uloge
        var currentRoles = await userManager.GetRolesAsync(user);
        var toRemove = currentRoles.Except(requestedRoles, StringComparer.OrdinalIgnoreCase).ToList();
        var toAdd = requestedRoles.Except(currentRoles, StringComparer.OrdinalIgnoreCase).ToList();

        if (toRemove.Count > 0)
            await userManager.RemoveFromRolesAsync(user, toRemove);
        if (toAdd.Count > 0)
            await userManager.AddToRolesAsync(user, toAdd);

        // Zamijeni pojedinačne override permisije
        var existingOverrides = await db.UserPermissionOverrides.Where(o => o.UserId == userId).ToListAsync(ct);
        if (existingOverrides.Count > 0)
            db.UserPermissionOverrides.RemoveRange(existingOverrides);

        foreach (var ov in (request.PermissionOverrides ?? []).DistinctBy(x => x.Permission))
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                UserId = userId,
                Permission = ov.Permission,
                IsGrant = ov.IsGrant
            });
        }

        // Zamijeni pristup klijentima (uključujući AllowedFiscalYear za revizora)
        var existingAccesses = await db.UserTenantAccesses.Where(a => a.UserId == userId).ToListAsync(ct);
        if (existingAccesses.Count > 0)
            db.UserTenantAccesses.RemoveRange(existingAccesses);

        foreach (var ta in (request.TenantAccesses ?? []).DistinctBy(x => x.TenantId))
        {
            db.UserTenantAccesses.Add(new UserTenantAccess
            {
                UserId = userId,
                TenantId = ta.TenantId,
                AccessLevel = ta.AccessLevel,
                AllowedFiscalYear = ta.AllowedFiscalYear,
                AssignedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AppUser", user.Id.ToString(), "AccessUpdated",
            changes: new
            {
                user.FullName,
                user.IsActive,
                user.MaxTenantsAllowed,
                roles = requestedRoles,
                overridesCount = request.PermissionOverrides?.Count ?? 0,
                tenantsCount = request.TenantAccesses?.Count ?? 0
            }, ct: ct);

        return await BuildUserDtoAsync(userId, ct);
    }

    public async Task<IReadOnlyList<AdminRoleDto>> ListRolesAsync(CancellationToken ct = default)
    {
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        var rolePerms = await db.RolePermissions.AsNoTracking().ToListAsync(ct);
        var userCounts = await db.UserRoles.AsNoTracking()
            .GroupBy(ur => ur.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoleId, x => x.Count, ct);

        return roles.Select(r => new AdminRoleDto(
            Id: r.Id,
            Name: r.Name ?? string.Empty,
            Description: r.Description,
            IsSystem: r.IsSystem,
            UserCount: userCounts.GetValueOrDefault(r.Id),
            Permissions: rolePerms.Where(rp => rp.RoleId == r.Id).Select(rp => rp.Permission).OrderBy(p => p).ToList()
        )).ToList();
    }

    public IReadOnlyList<string> ListAllPermissions() => Permissions.All.OrderBy(p => p).ToList();

    public async Task<AdminRoleDto> CreateRoleAsync(CreateRoleRequest request, CancellationToken ct = default)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length < 2 || name.Length > 100)
            throw DomainException.Validation("ROLE_NAME_INVALID", "Naziv uloge mora imati između 2 i 100 znakova.");

        if (await roleManager.FindByNameAsync(name) is not null)
            throw DomainException.Conflict("ROLE_EXISTS", "Uloga sa ovim nazivom već postoji.");

        var perms = ValidatePermissions(request.Permissions);

        var role = new AppRole
        {
            Name = name,
            Description = request.Description?.Trim() ?? string.Empty,
            IsSystem = false
        };

        var result = await roleManager.CreateAsync(role);
        if (!result.Succeeded)
            throw DomainException.Validation("ROLE_CREATE_FAILED",
                string.Join(" ", result.Errors.Select(e => e.Description)));

        foreach (var perm in perms)
        {
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, Permission = perm });
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AppRole", role.Id.ToString(), "Created",
            changes: new { role.Name, permissionsCount = perms.Count }, ct: ct);

        return new AdminRoleDto(role.Id, role.Name, role.Description, role.IsSystem, 0, perms);
    }

    public async Task<AdminRoleDto> UpdateRolePermissionsAsync(Guid roleId, UpdateRolePermissionsRequest request, CancellationToken ct = default)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct)
            ?? throw DomainException.NotFound("ROLE_NOT_FOUND", "Uloga nije pronađena.");

        var perms = ValidatePermissions(request.Permissions);

        if (request.Description is not null)
            role.Description = request.Description.Trim();

        var existing = await db.RolePermissions.Where(rp => rp.RoleId == roleId).ToListAsync(ct);
        if (existing.Count > 0)
            db.RolePermissions.RemoveRange(existing);

        foreach (var perm in perms)
        {
            db.RolePermissions.Add(new RolePermission { RoleId = roleId, Permission = perm });
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AppRole", role.Id.ToString(), "PermissionsUpdated",
            changes: new { role.Name, permissions = perms }, ct: ct);

        var userCount = await db.UserRoles.CountAsync(ur => ur.RoleId == roleId, ct);
        return new AdminRoleDto(role.Id, role.Name ?? string.Empty, role.Description, role.IsSystem, userCount, perms);
    }

    public async Task DeleteRoleAsync(Guid roleId, CancellationToken ct = default)
    {
        var role = await roleManager.FindByIdAsync(roleId.ToString())
            ?? throw DomainException.NotFound("ROLE_NOT_FOUND", "Uloga nije pronađena.");

        if (role.IsSystem)
            throw DomainException.PreconditionFailed("SYSTEM_ROLE_LOCKED", "Sistemske uloge nije moguće obrisati.");

        var assignedCount = await db.UserRoles.CountAsync(ur => ur.RoleId == roleId, ct);
        if (assignedCount > 0)
            throw DomainException.Conflict("ROLE_IN_USE", $"Ulogu koristi {assignedCount} korisnika. Prvo uklonite ulogu sa korisnika.");

        var result = await roleManager.DeleteAsync(role);
        if (!result.Succeeded)
            throw DomainException.Validation("ROLE_DELETE_FAILED",
                string.Join(" ", result.Errors.Select(e => e.Description)));

        await audit.LogAsync("AppRole", roleId.ToString(), "Deleted",
            changes: new { role.Name }, ct: ct);
    }

    private async Task ValidateRolesExistAsync(IReadOnlyList<string> roleNames)
    {
        foreach (var roleName in roleNames)
        {
            if (await roleManager.FindByNameAsync(roleName) is null)
                throw DomainException.Validation("ROLE_UNKNOWN", $"Uloga „{roleName}“ ne postoji.");
        }
    }

    private static List<string> ValidatePermissions(IReadOnlyList<string>? permissions)
    {
        var clean = (permissions ?? []).Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(p => p).ToList();
        var invalid = clean.Where(p => !Permissions.Exists(p)).ToList();
        if (invalid.Count > 0)
            throw DomainException.Validation("PERMISSION_UNKNOWN", $"Nepoznate permisije: {string.Join(", ", invalid)}.");
        return clean;
    }

    private static void ValidateOverrides(IReadOnlyList<UserPermissionOverrideDto>? overrides)
    {
        if (overrides is null || overrides.Count == 0)
            return;

        var invalid = overrides.Select(o => o.Permission).Where(p => !Permissions.Exists(p)).Distinct().ToList();
        if (invalid.Count > 0)
            throw DomainException.Validation("PERMISSION_UNKNOWN", $"Nepoznate permisije u izuzecima: {string.Join(", ", invalid)}.");
    }

    private async Task ValidateTenantsExistAsync(IReadOnlyList<AssignTenantAccessInput>? accesses, CancellationToken ct)
    {
        if (accesses is null || accesses.Count == 0)
            return;

        var ids = accesses.Select(a => a.TenantId).Distinct().ToList();
        var existingCount = await db.Tenants.CountAsync(t => ids.Contains(t.Id), ct);
        if (existingCount != ids.Count)
            throw DomainException.Validation("TENANT_UNKNOWN", "Jedna ili više odabranih firmi ne postoji.");

        foreach (var ta in accesses)
        {
            if (ta.AllowedFiscalYear.HasValue && ta.AllowedFiscalYear.Value is < 2000 or > 2100)
                throw DomainException.Validation("ALLOWED_YEAR_INVALID", "Dozvoljena fiskalna godina mora biti između 2000 i 2100.");
        }
    }

    private async Task<AdminUserDto> BuildUserDtoAsync(Guid userId, CancellationToken ct)
    {
        var all = await ListUsersAsync(ct);
        return all.First(u => u.Id == userId);
    }
}
