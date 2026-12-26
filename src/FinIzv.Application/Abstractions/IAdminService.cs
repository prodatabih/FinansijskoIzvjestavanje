using FinIzv.Domain.Entities;

namespace FinIzv.Application.Abstractions;

public sealed record UserTenantAccessDto(
    Guid TenantId,
    string TenantName,
    string TenantCode,
    TenantAccessLevel AccessLevel,
    int? AllowedFiscalYear);

public sealed record UserPermissionOverrideDto(
    string Permission,
    bool IsGrant);

public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string FullName,
    bool IsActive,
    bool MustChangePassword,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> Roles,
    IReadOnlyList<UserPermissionOverrideDto> PermissionOverrides,
    IReadOnlyList<UserTenantAccessDto> TenantAccesses,
    int MaxTenantsAllowed = 1);

public sealed record AssignTenantAccessInput(
    Guid TenantId,
    TenantAccessLevel AccessLevel = TenantAccessLevel.Full,
    int? AllowedFiscalYear = null);

public sealed record CreateAdminUserRequest(
    string Email,
    string FullName,
    string TemporaryPassword,
    IReadOnlyList<string> Roles,
    IReadOnlyList<AssignTenantAccessInput>? TenantAccesses = null,
    IReadOnlyList<UserPermissionOverrideDto>? PermissionOverrides = null,
    int MaxTenantsAllowed = 1);

public sealed record UpdateAdminUserAccessRequest(
    string FullName,
    bool IsActive,
    IReadOnlyList<string> Roles,
    IReadOnlyList<AssignTenantAccessInput> TenantAccesses,
    IReadOnlyList<UserPermissionOverrideDto> PermissionOverrides,
    int? MaxTenantsAllowed = null);

public sealed record AdminRoleDto(
    Guid Id,
    string Name,
    string Description,
    bool IsSystem,
    int UserCount,
    IReadOnlyList<string> Permissions);

public sealed record CreateRoleRequest(
    string Name,
    string Description,
    IReadOnlyList<string> Permissions);

public sealed record UpdateRolePermissionsRequest(
    string? Description,
    IReadOnlyList<string> Permissions);

/// <summary>
/// Administracija korisnika, dinamičkih rola, permisija i pristupa klijentima (multi-tenant RBAC).
/// </summary>
public interface IAdminService
{
    Task<IReadOnlyList<AdminUserDto>> ListUsersAsync(CancellationToken ct = default);
    Task<AdminUserDto> CreateUserAsync(CreateAdminUserRequest request, CancellationToken ct = default);
    Task<AdminUserDto> UpdateUserAccessAsync(Guid userId, UpdateAdminUserAccessRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<AdminRoleDto>> ListRolesAsync(CancellationToken ct = default);
    IReadOnlyList<string> ListAllPermissions();
    Task<AdminRoleDto> CreateRoleAsync(CreateRoleRequest request, CancellationToken ct = default);
    Task<AdminRoleDto> UpdateRolePermissionsAsync(Guid roleId, UpdateRolePermissionsRequest request, CancellationToken ct = default);
    Task DeleteRoleAsync(Guid roleId, CancellationToken ct = default);
}
