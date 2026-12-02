using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpImportTemplateTools(McpToolRunner runner, ImportTemplateService templates)
{
    [McpMirrors(typeof(ImportTemplatesController), nameof(ImportTemplatesController.List))]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    [McpServerTool(Name = "sabloni_uvoza", ReadOnly = true, Title = "Šabloni uvoza")]
    [Description("Vraća sačuvane ERP šablone mapiranja kolona za uvoz bruto bilansa i kartica.")]
    public Task<string> SabloniUvoza(
        [Description("Opcioni Id firme (GUID) za uključivanje klijentskih šablona.")] Guid? firmaId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("sabloni_uvoza", new { firmaId }, () => templates.ListAsync(firmaId, ct), ct);

    [McpMirrors(typeof(ImportTemplatesController), nameof(ImportTemplatesController.Create))]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    [McpServerTool(Name = "kreiraj_sablon_uvoza", ReadOnly = false, Title = "Kreiraj šablon uvoza")]
    [Description("Čuva novi ERP šablon mapiranja kolona. Prije poziva pokaži korisniku naziv, ERP i mapiranje kolona i traži izričitu potvrdu.")]
    public Task<string> KreirajSablonUvoza(
        [Description("Naziv šablona.")] string naziv,
        [Description("Naziv ERP sistema (npr. Pantheon, Finansijsko).")] string erpNaziv,
        [Description("Opcioni Id firme (null za zajednički šablon servisa).")] Guid? firmaId = null,
        [Description("Separator CSV kolona (npr. ';').")] string separator = ";",
        [Description("Decimalni znak (',' ili '.').")] string decimalniZnak = ",",
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_sablon_uvoza", new { naziv, erpNaziv, firmaId, separator, decimalniZnak },
            () => templates.CreateAsync(new CreateImportTemplateRequest(
                firmaId, naziv, erpNaziv, ImportSourceType.TrialBalance,
                new TrialBalanceColumnMap(), separator, true, decimalniZnak), ct), ct);

    [McpMirrors(typeof(ImportTemplatesController), nameof(ImportTemplatesController.Delete))]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    [McpServerTool(Name = "obrisi_sablon_uvoza", ReadOnly = false, Destructive = true, Title = "Obriši šablon uvoza")]
    [Description("Briše ERP šablon uvoza po Id-u. Prije poziva pokaži korisniku naziv šablona koji se briše i traži izričitu potvrdu.")]
    public Task<string> ObrisiSablonUvoza(
        [Description("Id šablona uvoza (GUID).")] Guid id,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_sablon_uvoza", new { id }, () => templates.DeleteAsync(id, ct), ct);
}
