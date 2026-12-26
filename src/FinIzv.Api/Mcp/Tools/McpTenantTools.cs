using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpTenantTools(McpToolRunner runner, TenantService tenants)
{
    [McpMirrors(typeof(TenantsController), nameof(TenantsController.List))]
    [HasAnyPermission(Permissions.TenantsAssignedRead, Permissions.TenantsAllRead)]
    [McpServerTool(Name = "firme", ReadOnly = true, Title = "Firme")]
    [Description("Vraća listu firmi (klijenata) kojima korisnik ima pristup. Moguće je filtrirati po nazivu, šifri ili JIB-u.")]
    public Task<string> Firme(
        [Description("Opcioni tekst za pretragu po nazivu, šifri ili JIB-u firme.")] string? pretraga = null,
        [Description("Uključi i neaktivne firme (podrazumijevano false).")] bool ukljuciNeaktivne = false,
        CancellationToken ct = default) =>
        runner.RunAsync("firme", new { pretraga, ukljuciNeaktivne },
            () => tenants.ListAsync(pretraga, ukljuciNeaktivne, ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.Get))]
    [HasAnyPermission(Permissions.TenantsAssignedRead, Permissions.TenantsAllRead)]
    [McpServerTool(Name = "firma", ReadOnly = true, Title = "Detalji firme")]
    [Description("Vraća detalje jedne firme po njenom Id-u (šifra, naziv, JIB, entitet/jurisdikcija, veličina, PDV status, valuta, VIP).")]
    public Task<string> Firma(
        [Description("Jedinstveni Id firme (GUID).")] Guid id,
        CancellationToken ct = default) =>
        runner.RunAsync("firma", new { id }, () => tenants.GetByIdAsync(id, ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.Create))]
    [HasAnyPermission(Permissions.TenantsAllWrite, Permissions.TenantsAssignedWrite)]
    [McpServerTool(Name = "kreiraj_firmu", ReadOnly = false, Title = "Kreiraj firmu")]
    [Description("Kreira novu firmu (klijenta) u registru. Jurisdikcija je FBiH, RS ili BrckoDistrikt; veličina Micro, Small, Medium ili Large; valuta npr. BAM. Prije poziva pokaži korisniku sve podatke nove firme i traži izričitu potvrdu.")]
    public Task<string> KreirajFirmu(
        [Description("Kratka jedinstvena šifra firme (npr. TRG-01).")] string sifra,
        [Description("Puni naziv firme.")] string naziv,
        [Description("Jedinstveni identifikacioni broj (JIB, 8–16 cifara).")] string jib,
        [Description("Entitet / kontni okvir: FBiH, RS ili BrckoDistrikt.")] Jurisdiction jurisdikcija = Jurisdiction.FBiH,
        [Description("Veličina pravnog lica: Micro, Small, Medium ili Large.")] EntitySizeCategory velicina = EntitySizeCategory.Small,
        [Description("Da li je firma PDV obveznik.")] bool pdvObveznik = true,
        [Description("Troslovna ISO valuta (npr. BAM ili EUR).")] string valuta = "BAM",
        [Description("Da li klijent ima VIP mjesečni paket.")] bool vip = false,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_firmu", new { sifra, naziv, jib, jurisdikcija, velicina, pdvObveznik, valuta, vip },
            () => tenants.CreateAsync(new CreateTenantRequest(sifra, naziv, jib, jurisdikcija, velicina, pdvObveznik, valuta, vip, null), ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.Update))]
    [HasAnyPermission(Permissions.TenantsAllWrite, Permissions.TenantsAssignedWrite)]
    [McpServerTool(Name = "izmijeni_firmu", ReadOnly = false, Title = "Izmijeni firmu")]
    [Description("Mijenja podatke postojeće firme u registru. Prije poziva pokaži korisniku stare i nove vrijednosti i traži izričitu potvrdu.")]
    public Task<string> IzmijeniFirmu(
        [Description("Jedinstveni Id firme (GUID).")] Guid id,
        [Description("Novi puni naziv firme.")] string naziv,
        [Description("JIB firme (8–16 cifara).")] string jib,
        [Description("Entitet / kontni okvir: FBiH, RS ili BrckoDistrikt.")] Jurisdiction jurisdikcija,
        [Description("Veličina pravnog lica: Micro, Small, Medium ili Large.")] EntitySizeCategory velicina,
        [Description("Da li je firma PDV obveznik.")] bool pdvObveznik,
        [Description("Troslovna ISO valuta (npr. BAM).")] string valuta,
        [Description("Da li klijent ima VIP mjesečni paket.")] bool vip,
        [Description("Da li je firma aktivna.")] bool aktivna = true,
        CancellationToken ct = default) =>
        runner.RunAsync("izmijeni_firmu", new { id, naziv, jib, jurisdikcija, velicina, pdvObveznik, valuta, vip, aktivna },
            () => tenants.UpdateAsync(id, new UpdateTenantRequest(naziv, jib, jurisdikcija, velicina, pdvObveznik, valuta, vip, aktivna, null), ct), ct);

    [McpMirrors(typeof(TenantsController), nameof(TenantsController.Delete))]
    [HasPermission(Permissions.TenantsAllWrite)]
    [McpServerTool(Name = "obrisi_firmu", ReadOnly = false, Destructive = true, Title = "Obriši firmu")]
    [Description("Trajno briše firmu po Id-u. Prije poziva pokaži korisniku tačan naziv i šifru firme koja se briše i traži izričitu potvrdu.")]
    public Task<string> ObrisiFirmu(
        [Description("Jedinstveni Id firme (GUID).")] Guid id,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_firmu", new { id }, () => tenants.DeleteAsync(id, ct), ct);
}
