using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Engine;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpAnalyticsTools(McpToolRunner runner, AnalyticsService analytics)
{
    [McpMirrors(typeof(AnalyticsController), nameof(AnalyticsController.Query))]
    [HasPermission(Permissions.AnalyticsAssignedQuery)]
    [McpServerTool(Name = "analiticki_upit", ReadOnly = true, Title = "Strukturisani analitički upit")]
    [Description("Izvršava sigurni read-only deterministički upit nad aktivnim bruto bilansom (trial_balance) ili analitičkim karticama (ledger) firme, sa filtriranjem po kontima, partneru, datumu i iznosu te grupisanjem.")]
    public Task<string> AnalitickiUpit(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Izvor podataka: trial_balance ili ledger.")] string izvor = "trial_balance",
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        [Description("Opciona fiskalna godina (npr. 2025).")] int? godina = null,
        [Description("Opcioni prefiksi konta odvojeni zarezom (npr. '53,52').")] string? prefiksiKonta = null,
        [Description("Opcioni dio naziva partnera.")] string? partner = null,
        [Description("Opcioni tekst u opisu ili nazivu konta.")] string? opis = null,
        [Description("Opcioni početni datum knjiženja (ISO yyyy-MM-dd).")] DateOnly? od = null,
        [Description("Opcioni završni datum knjiženja (ISO yyyy-MM-dd).")] DateOnly? @do = null,
        [Description("Opcioni minimalni iznos.")] decimal? minIznos = null,
        [Description("Opcioni maksimalni iznos.")] decimal? maxIznos = null,
        [Description("Grupisanje: none, account, account_class, month, partner ili period.")] string grupisanje = "account",
        [Description("Metrika: abs_balance, net_balance, debit, credit ili count.")] string metrika = "abs_balance",
        [Description("Smjer sortiranja: desc ili asc.")] string smjer = "desc",
        [Description("Maksimalan broj redova (1–500).")] int limit = 100,
        CancellationToken ct = default)
    {
        var prefixes = string.IsNullOrWhiteSpace(prefiksiKonta)
            ? null
            : prefiksiKonta.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var dsl = new AnalyticalQueryDsl(
            Dataset: izvor,
            FiscalPeriodId: periodId,
            Year: godina,
            AccountPrefixes: prefixes,
            PartnerContains: partner,
            DescriptionContains: opis,
            DateFrom: od,
            DateTo: @do,
            MinAmount: minIznos,
            MaxAmount: maxIznos,
            GroupBy: grupisanje,
            Metric: metrika,
            SortDirection: smjer,
            Limit: limit);

        return runner.RunAsync("analiticki_upit", new { firmaId, izvor, periodId, godina, prefiksiKonta, partner, grupisanje, metrika, limit },
            () => analytics.ExecuteQueryAsync(firmaId, dsl, ct), ct);
    }

    [McpMirrors(typeof(AnalyticsController), nameof(AnalyticsController.Ask))]
    [HasPermission(Permissions.AnalyticsAssignedQuery)]
    [McpServerTool(Name = "pitaj_podatke", ReadOnly = true, Title = "Pitaj podatke (prirodni jezik)")]
    [Description("Prevodi pitanje na bosanskom jeziku u sigurni read-only analitički upit i vraća deterministički obračunate stavke, korišćena konta i objašnjenje formule bez AI računanja brojeva.")]
    public Task<string> PitajPodatke(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Pitanje na bosanskom jeziku (npr. 'Prikaži sve troškove marketinga preko 1.000 KM po mjesecima').")] string pitanje,
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("pitaj_podatke", new { firmaId, pitanje, periodId },
            () => analytics.AskNaturalLanguageAsync(firmaId, pitanje, periodId, ct), ct);

    [McpMirrors(typeof(AnalyticsController), nameof(AnalyticsController.ListSaved))]
    [HasPermission(Permissions.AnalyticsAssignedQuery)]
    [McpServerTool(Name = "sacuvane_analize", ReadOnly = true, Title = "Lista sačuvanih analiza")]
    [Description("Vraća listu sačuvanih ad-hoc analitičkih šablona za odabranu firmu.")]
    public Task<string> SacuvaneAnalize(
        [Description("Id firme (GUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvane_analize", new { firmaId },
            () => analytics.ListSavedAsync(firmaId, ct), ct);

    [McpMirrors(typeof(AnalyticsController), nameof(AnalyticsController.RunSaved))]
    [HasPermission(Permissions.AnalyticsAssignedQuery)]
    [McpServerTool(Name = "pokreni_sacuvanu_analizu", ReadOnly = true, Title = "Pokreni sačuvanu analizu")]
    [Description("Ponovo deterministički izvršava ranije sačuvani analitički šablon (opciono za drugi fiskalni period).")]
    public Task<string> PokreniSacuvanuAnalizu(
        [Description("Id sačuvane analize (GUID).")] Guid analizaId,
        [Description("Opcioni Id fiskalnog perioda kojim se zamjenjuje period u šablonu.")] Guid? periodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("pokreni_sacuvanu_analizu", new { analizaId, periodId },
            () => analytics.RunSavedAsync(analizaId, periodId, ct), ct);

    [McpMirrors(typeof(AnalyticsController), nameof(AnalyticsController.Save))]
    [HasPermission(Permissions.AnalyticsAssignedSave)]
    [McpServerTool(Name = "sacuvaj_analizu", ReadOnly = false, Title = "Sačuvaj analitički šablon")]
    [Description("Čuva ad-hoc analitički upit kao šablon za ponovnu upotrebu. Prije poziva pokaži korisniku naziv, opis i parametre upita i traži izričitu potvrdu.")]
    public Task<string> SacuvajAnalizu(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Naziv šablona analize (2–150 znakova).")] string naziv,
        [Description("Izvorno pitanje na prirodnom jeziku.")] string pitanje,
        [Description("Tipizirani DSL upit.")] AnalyticalQueryDsl dsl,
        [Description("Opcioni opis šablona.")] string? opis = null,
        [Description("Tip prikaza: table ili bar.")] string tipGrafikona = "table",
        [Description("Da li je analiza dijeljena sa svim korisnicima firme (podrazumijevano true).")] bool dijeljenoSaFirmom = true,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_analizu", new { firmaId, naziv, tipGrafikona, dijeljenoSaFirmom },
            () => analytics.SaveAnalysisAsync(new SaveAnalysisRequest(firmaId, naziv, opis, pitanje, dsl, tipGrafikona, dijeljenoSaFirmom), ct), ct);

    [McpMirrors(typeof(AnalyticsController), nameof(AnalyticsController.DeleteSaved))]
    [HasPermission(Permissions.AnalyticsAssignedSave)]
    [McpServerTool(Name = "obrisi_sacuvanu_analizu", ReadOnly = false, Title = "Obriši sačuvanu analizu")]
    [Description("Trajno briše sačuvani analitički šablon. Prije poziva pokaži korisniku naziv šablona i traži izričitu potvrdu.")]
    public Task<string> ObrisiSacuvanuAnalizu(
        [Description("Id sačuvane analize (GUID).")] Guid analizaId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_sacuvanu_analizu", new { analizaId }, async () =>
        {
            await analytics.DeleteSavedAsync(analizaId, ct);
            return new { obrisano = true, analizaId };
        }, ct);
}
