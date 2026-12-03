using FinIzv.Api.Mcp;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

/// <summary>
/// Administracija korisnika, dinamičkih rola, permisija i pristupa klijentima (multi-tenant RBAC).
/// </summary>
[ApiController]
[Route("api/v1/admin")]
public sealed class AdminController(IAdminService admin) : ControllerBase
{
    [HttpGet("users")]
    [HasPermission(Permissions.UsersAllManage)]
    public async Task<ActionResult<IReadOnlyList<AdminUserDto>>> ListUsers(CancellationToken ct = default) =>
        Ok(await admin.ListUsersAsync(ct));

    [HttpPost("users")]
    [HasPermission(Permissions.UsersAllManage)]
    [NoMcp("Kreiranje korisničkog naloga sa inicijalnom lozinkom vrši se isključivo kroz aplikaciju.")]
    public async Task<ActionResult<AdminUserDto>> CreateUser(
        [FromBody] CreateAdminUserRequest request,
        CancellationToken ct = default) =>
        Ok(await admin.CreateUserAsync(request, ct));

    [HttpPut("users/{id:guid}/access")]
    [HasPermission(Permissions.UsersAllManage)]
    public async Task<ActionResult<AdminUserDto>> UpdateUserAccess(
        Guid id,
        [FromBody] UpdateAdminUserAccessRequest request,
        CancellationToken ct = default) =>
        Ok(await admin.UpdateUserAccessAsync(id, request, ct));

    [HttpGet("roles")]
    [HasPermission(Permissions.RolesAllManage)]
    public async Task<ActionResult<IReadOnlyList<AdminRoleDto>>> ListRoles(CancellationToken ct = default) =>
        Ok(await admin.ListRolesAsync(ct));

    [HttpGet("permissions")]
    [HasPermission(Permissions.RolesAllManage)]
    public ActionResult<IReadOnlyList<string>> ListPermissions() =>
        Ok(admin.ListAllPermissions());

    [HttpPost("roles")]
    [HasPermission(Permissions.RolesAllManage)]
    public async Task<ActionResult<AdminRoleDto>> CreateRole(
        [FromBody] CreateRoleRequest request,
        CancellationToken ct = default) =>
        Ok(await admin.CreateRoleAsync(request, ct));

    [HttpPut("roles/{id:guid}/permissions")]
    [HasPermission(Permissions.RolesAllManage)]
    public async Task<ActionResult<AdminRoleDto>> UpdateRolePermissions(
        Guid id,
        [FromBody] UpdateRolePermissionsRequest request,
        CancellationToken ct = default) =>
        Ok(await admin.UpdateRolePermissionsAsync(id, request, ct));

    [HttpDelete("roles/{id:guid}")]
    [HasPermission(Permissions.RolesAllManage)]
    public async Task<IActionResult> DeleteRole(Guid id, CancellationToken ct = default)
    {
        await admin.DeleteRoleAsync(id, ct);
        return NoContent();
    }
}
