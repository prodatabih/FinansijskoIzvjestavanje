using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpMappingTools(McpToolRunner runner, SchemaAndMappingService service)
{
    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.ListSchemas))]
    [HasPermission(Permissions.SchemasAllRead)]
    [McpServerTool(Name = "aop_seme", ReadOnly = true, Title = "AOP šeme")]
    [Description("Vraća listu aktivnih verzionisanih zakonskih AOP šema (FBiH – FIA i RS – APIF) za Bilans stanja i Bilans uspjeha.")]
    public Task<string> AopSeme(
        [Description("Opcioni filter entiteta: FBiH, RS ili BrckoDistrikt.")] Jurisdiction? jurisdikcija = null,
        [Description("Opcioni tip izvještaja: BalanceSheet ili IncomeStatement.")] StatementType? tipIzvjestaja = null,
        CancellationToken ct = default) =>
        runner.RunAsync("aop_seme", new { jurisdikcija, tipIzvjestaja },
            () => service.ListSchemasAsync(jurisdikcija, tipIzvjestaja, ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.GetSchema))]
    [HasPermission(Permissions.SchemasAllRead)]
    [McpServerTool(Name = "aop_sema", ReadOnly = true, Title = "Detalji AOP šeme")]
    [Description("Vraća sve AOP pozicije, sekcije i determinističke formule za odabranu zakonsku šemu.")]
    public Task<string> AopSema(
        [Description("Id AOP šeme (GUID).")] Guid semaId,
        CancellationToken ct = default) =>
        runner.RunAsync("aop_sema", new { semaId }, () => service.GetSchemaAsync(semaId, ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.ListMappings))]
    [HasPermission(Permissions.MappingsAssignedRead)]
    [McpServerTool(Name = "mapiranja_konta", ReadOnly = true, Title = "Mapiranja konta")]
    [Description("Vraća sistemska i klijentska pravila mapiranja konta na AOP pozicije za odabranu firmu i šemu.")]
    public Task<string> MapiranjaKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id AOP šeme (GUID).")] Guid semaId,
        CancellationToken ct = default) =>
        runner.RunAsync("mapiranja_konta", new { firmaId, semaId },
            () => service.ListMappingsAsync(firmaId, semaId, ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.GetUnmapped))]
    [HasPermission(Permissions.MappingsAssignedRead)]
    [McpServerTool(Name = "nemapirana_konta", ReadOnly = true, Title = "Nemapirana konta")]
    [Description("Vraća konta sa zaključnim saldom različitim od nule koja nemaju odobreno AOP mapiranje i blokiraju finalizaciju izvještaja.")]
    public Task<string> NemapiranaKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("nemapirana_konta", new { firmaId, periodId },
            () => service.GetUnmappedAccountsAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.UpsertMapping))]
    [HasPermission(Permissions.MappingsAssignedWrite)]
    [McpServerTool(Name = "sacuvaj_mapiranje", ReadOnly = false, Title = "Sačuvaj mapiranje konta")]
    [Description("Kreira ili mijenja klijentsko pravilo mapiranja konta/prefiksa (npr. '205*') na AOP poziciju. Prije poziva pokaži korisniku konto, ciljnu AOP poziciju i firmu i traži izričitu potvrdu.")]
    public Task<string> SacuvajMapiranje(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id AOP šeme (GUID).")] Guid semaId,
        [Description("Id detaljne AOP linije (GUID).")] Guid aopLinijaId,
        [Description("Šablon konta (tačan konto npr. '2050' ili prefiks npr. '205*').")] string sablonKonta,
        [Description("Odmah odobri pravilo (podrazumijevano true).")] bool odmahOdobri = true,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_mapiranje", new { firmaId, semaId, aopLinijaId, sablonKonta, odmahOdobri },
            () => service.UpsertMappingAsync(new UpsertAccountMappingRequest(firmaId, semaId, aopLinijaId, sablonKonta, odmahOdobri), ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.ApproveMapping))]
    [HasPermission(Permissions.MappingsAssignedApprove)]
    [McpServerTool(Name = "odobri_mapiranje", ReadOnly = false, Title = "Odobri mapiranje")]
    [Description("Odobrava predloženo pravilo mapiranja konta kako bi postalo determinističko pravilo. Prije poziva pokaži korisniku pravilo i traži izričitu potvrdu.")]
    public Task<string> OdobriMapiranje(
        [Description("Id mapiranja (GUID).")] Guid mapiranjeId,
        CancellationToken ct = default) =>
        runner.RunAsync("odobri_mapiranje", new { mapiranjeId }, () => service.ApproveMappingAsync(mapiranjeId, ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.DeleteMapping))]
    [HasPermission(Permissions.MappingsAssignedWrite)]
    [McpServerTool(Name = "obrisi_mapiranje", ReadOnly = false, Destructive = true, Title = "Obriši klijentsko mapiranje")]
    [Description("Briše klijentsko pravilo mapiranja konta (sistemska pravila ostaju zaštićena). Prije poziva pokaži korisniku šablon konta koji se briše i traži izričitu potvrdu.")]
    public Task<string> ObrisiMapiranje(
        [Description("Id mapiranja (GUID).")] Guid mapiranjeId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_mapiranje", new { mapiranjeId }, () => service.DeleteMappingAsync(mapiranjeId, ct), ct);

    [McpMirrors(typeof(SchemasAndMappingsController), nameof(SchemasAndMappingsController.SuggestMappings))]
    [HasPermission(Permissions.MappingsAssignedWrite)]
    [McpServerTool(Name = "predlozi_mapiranja", ReadOnly = false, Title = "Predloži AOP mapiranja (AI)")]
    [Description("Generiše Human-in-the-Loop prijedloge AOP mapiranja za sva nemapirana konta sa saldom ≠ 0 (status Suggested čeka potvrdu računovođe). Prije poziva pokaži korisniku firmu i period i traži izričitu potvrdu.")]
    public Task<string> PredloziMapiranja(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("predlozi_mapiranja", new { firmaId, periodId },
            () => service.SuggestMappingsAsync(firmaId, periodId, ct), ct);
}
