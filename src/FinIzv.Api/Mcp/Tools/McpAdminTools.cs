using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpAdminTools(McpToolRunner runner, IAdminService admin)
{
    [McpMirrors(typeof(AdminController), nameof(AdminController.ListUsers))]
    [HasPermission(Permissions.UsersAllManage)]
    [McpServerTool(Name = "korisnici", ReadOnly = true, Title = "Lista korisnika")]
    [Description("Vraća listu svih korisničkih naloga sa dodijeljenim ulogama, izuzecima permisija i pristupima firmama.")]
    public Task<string> Korisnici(CancellationToken ct = default) =>
        runner.RunAsync("korisnici", null, () => admin.ListUsersAsync(ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.UpdateUserAccess))]
    [HasPermission(Permissions.UsersAllManage)]
    [McpServerTool(Name = "izmijeni_pristup_korisnika", ReadOnly = false, Title = "Izmijeni pristup korisnika")]
    [Description("Ažurira status, uloge, pojedinačne izuzetke permisija i pristup firmama (uključujući ograničenje na fiskalnu godinu za revizora). Prije poziva pokaži korisniku tačno šta se mijenja i traži izričitu potvrdu.")]
    public Task<string> IzmijeniPristupKorisnika(
        [Description("Id korisnika (GUID).")] Guid korisnikId,
        [Description("Ime i prezime korisnika.")] string punoIme,
        [Description("Da li je nalog aktivan.")] bool aktivan,
        [Description("Lista naziva dodijeljenih uloga.")] IReadOnlyList<string> uloge,
        [Description("Lista dodijeljenih pristupa firmama.")] IReadOnlyList<AssignTenantAccessInput> pristupiFirmama,
        [Description("Lista pojedinačnih Grant/Revoke izuzetaka permisija.")] IReadOnlyList<UserPermissionOverrideDto> izuzeciPermisija,
        [Description("Opcioni maksimalan broj firmi koje korisnik može sam otvoriti.")] int? maxBrojFirmi = null,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_pristup_korisnika", new { korisnikId, punoIme, aktivan, uloge, brojFirmi = pristupiFirmama.Count, maxBrojFirmi },
            () => admin.UpdateUserAccessAsync(korisnikId, new UpdateAdminUserAccessRequest(punoIme, aktivan, uloge, pristupiFirmama, izuzeciPermisija, maxBrojFirmi), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.ListRoles))]
    [HasPermission(Permissions.RolesAllManage)]
    [McpServerTool(Name = "uloge", ReadOnly = true, Title = "Lista uloga i permisija")]
    [Description("Vraća sve dinamičke uloge u sistemu sa brojem korisnika i dodijeljenim permisijama.")]
    public Task<string> Uloge(CancellationToken ct = default) =>
        runner.RunAsync("uloge", null, () => admin.ListRolesAsync(ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.ListPermissions))]
    [HasPermission(Permissions.RolesAllManage)]
    [McpServerTool(Name = "sve_permisije", ReadOnly = true, Title = "Katalog svih permisija")]
    [Description("Vraća kompletnu listu svih sistemskih permisija dostupnih za dodjelu ulogama i izuzecima.")]
    public Task<string> SvePermisije(CancellationToken ct = default) =>
        runner.RunAsync("sve_permisije", null, () => Task.FromResult(admin.ListAllPermissions()), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.CreateRole))]
    [HasPermission(Permissions.RolesAllManage)]
    [McpServerTool(Name = "kreiraj_ulogu", ReadOnly = false, Title = "Kreiraj novu ulogu")]
    [Description("Kreira novu dinamičku ulogu sa zadatim skupom permisija. Prije poziva pokaži naziv, opis i permisije nove uloge i traži izričitu potvrdu.")]
    public Task<string> KreirajUlogu(
        [Description("Naziv nove uloge (2–100 znakova).")] string naziv,
        [Description("Opis uloge.")] string opis,
        [Description("Lista permisija za novu ulogu.")] IReadOnlyList<string> permisije,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_ulogu", new { naziv, brojPermisija = permisije.Count },
            () => admin.CreateRoleAsync(new CreateRoleRequest(naziv, opis, permisije), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.UpdateRolePermissions))]
    [HasPermission(Permissions.RolesAllManage)]
    [McpServerTool(Name = "izmijeni_permisije_uloge", ReadOnly = false, Title = "Izmijeni permisije uloge")]
    [Description("Zamjenjuje skup permisija postojeće uloge. Prije poziva pokaži korisniku stare i nove permisije uloge i traži izričitu potvrdu.")]
    public Task<string> IzmijeniPermisijeUloge(
        [Description("Id uloge (GUID).")] Guid ulogaId,
        [Description("Nova lista permisija za ulogu.")] IReadOnlyList<string> permisije,
        [Description("Opcioni novi opis uloge.")] string? opis = null,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_permisije_uloge", new { ulogaId, brojPermisija = permisije.Count },
            () => admin.UpdateRolePermissionsAsync(ulogaId, new UpdateRolePermissionsRequest(opis, permisije), ct), ct);

    [McpMirrors(typeof(AdminController), nameof(AdminController.DeleteRole))]
    [HasPermission(Permissions.RolesAllManage)]
    [McpServerTool(Name = "obrisi_ulogu", ReadOnly = false, Title = "Obriši prilagođenu ulogu")]
    [Description("Briše prilagođenu (nesistemsku) ulogu koja nema dodijeljenih korisnika. Prije poziva pokaži korisniku naziv uloge i traži izričitu potvrdu.")]
    public Task<string> ObrisiUlogu(
        [Description("Id uloge (GUID).")] Guid ulogaId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_ulogu", new { ulogaId }, async () =>
        {
            await admin.DeleteRoleAsync(ulogaId, ct);
            return new { obrisano = true, ulogaId };
        }, ct);
}
