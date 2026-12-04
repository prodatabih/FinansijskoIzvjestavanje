using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Engine;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpControllingTools(McpToolRunner runner, ControllingService controlling)
{
    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetManagementPnl))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "upravljacki_bilans_uspjeha", ReadOnly = true, Title = "Upravljački Bilans uspjeha (Management P&L)")]
    [Description("Deterministički obračunava Upravljački Bilans uspjeha sa Bruto maržom, EBITDA, EBIT, EBT i Neto dobiti. Podržava modove Period, MoM, YoY, YTD i LTM te opciono filtriranje po dimenzijama.")]
    public Task<string> UpravljackiBilansUspjeha(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Mod poređenja: Period, MoM, YoY, YTD ili LTM.")] string mod = "Period",
        [Description("Opcioni mjesec (1–12) za mjesečni / YTD / LTM obračun.")] int? mjesec = null,
        [Description("Opcioni profitni centar.")] string? profitniCentar = null,
        [Description("Opciono mjesto troška.")] string? mjestoTroska = null,
        [Description("Opcioni kod projekta.")] string? projekat = null,
        CancellationToken ct = default) =>
        runner.RunAsync("upravljacki_bilans_uspjeha", new { firmaId, periodId, mod, mjesec, profitniCentar, mjestoTroska, projekat },
            () => controlling.GetManagementPnlAsync(firmaId, periodId, mod, mjesec, profitniCentar, mjestoTroska, projekat, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetCostWaterfall))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "struktura_troskova_waterfall", ReadOnly = true, Title = "Struktura troškova (Cost Waterfall)")]
    [Description("Prikazuje kaskadni pregled koliko procenata prihoda odlazi na COGS, plate, energiju, transport, marketing, zakup, amortizaciju i porez sve do neto marže.")]
    public Task<string> StrukturaTroskovaWaterfall(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Mod: Period, MoM, YoY, YTD ili LTM.")] string mod = "Period",
        [Description("Opcioni mjesec (1–12).")] int? mjesec = null,
        CancellationToken ct = default) =>
        runner.RunAsync("struktura_troskova_waterfall", new { firmaId, periodId, mod, mjesec },
            () => controlling.GetCostWaterfallAsync(firmaId, periodId, mod, mjesec, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetMonthlyTrend))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "mjesecni_trend_pnl", ReadOnly = true, Title = "Mjesečni trend prihoda i EBITDA")]
    [Description("Vraća 12-mjesečnu seriju prihoda, COGS-a, OPEX-a, EBITDA, EBIT i neto dobiti za odabranu fiskalnu godinu iz glavne knjige (ili mjesečnih bruto bilansa).")]
    public Task<string> MjesecniTrendPnl(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina (npr. 2025).")] int godina,
        CancellationToken ct = default) =>
        runner.RunAsync("mjesecni_trend_pnl", new { firmaId, godina },
            () => controlling.GetMonthlyTrendAsync(firmaId, godina, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.DrillDown))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "drilldown_stavke_knjizenja", ReadOnly = true, Title = "Drill-down do stavki glavne knjige")]
    [Description("Vraća pojedinačna knjiženja iz glavne knjige sortirana od najvećeg iznosa za zadatu upravljačku P&L kategoriju, AOP poziciju ili prefikse konta.")]
    public Task<string> DrilldownStavkeKnjizenja(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opciona šifra upravljačke P&L kategorije (npr. OPEX_MARKETING, OPEX_PAYROLL).")] string? pnlKategorija = null,
        [Description("Opciona AOP šifra iz BS/BU.")] string? aopSifra = null,
        [Description("Opcioni prefiksi konta odvojeni zarezom (npr. '535,536').")] string? prefiksiKonta = null,
        [Description("Opcioni mjesec (1–12).")] int? mjesec = null,
        [Description("Opcioni profitni centar.")] string? profitniCentar = null,
        [Description("Opciono mjesto troška.")] string? mjestoTroska = null,
        [Description("Opcioni projekat.")] string? projekat = null,
        [Description("Maksimalan broj stavki (1–500).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("drilldown_stavke_knjizenja", new { firmaId, periodId, pnlKategorija, aopSifra, prefiksiKonta, mjesec, limit },
            () => controlling.DrillDownAsync(firmaId, periodId, pnlKategorija, aopSifra, prefiksiKonta, mjesec, profitniCentar, mjestoTroska, projekat, limit, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetPnlRules))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "upravljacka_pnl_pravila", ReadOnly = true, Title = "Pravila mapiranja Upravljačkog P&L-a")]
    [Description("Vraća aktivna pravila mapiranja prefiksa konta na upravljačke P&L kategorije za firmu.")]
    public Task<string> UpravljackaPnlPravila(
        [Description("Id firme (GUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("upravljacka_pnl_pravila", new { firmaId },
            () => controlling.GetPnlRulesAsync(firmaId, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.SavePnlRules))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "sacuvaj_pnl_pravila", ReadOnly = false, Title = "Sačuvaj pravila Upravljačkog P&L-a")]
    [Description("Zamjenjuje pravila mapiranja prefiksa konta u upravljačke P&L kategorije za odabranu firmu.")]
    public Task<string> SacuvajPnlPravila(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Lista pravila mapiranja (CategoryCode, CategoryLabel, AccountPrefix, SortOrder).")] IReadOnlyList<PnlRuleDefinition> pravila,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_pnl_pravila", new { firmaId, count = pravila.Count },
            () => controlling.SavePnlRulesAsync(new SavePnlRulesRequest(firmaId, pravila), ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetRollingAnomalies))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "anomalije_rolling_pregled", ReadOnly = true, Title = "Napredne anomalije (pomični prosjek i neprirodna salda)")]
    [Description("Detektuje konta koja odstupaju više od zadatog praga (podrazumijevano 20%) u odnosu na prosjek prethodnih mjeseci te neprirodna salda po klasama, uz status pregleda.")]
    public Task<string> AnomalijeRollingPregled(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Prag odstupanja u procentima (podrazumijevano 20).")] decimal pragProcenta = 20m,
        CancellationToken ct = default) =>
        runner.RunAsync("anomalije_rolling_pregled", new { firmaId, periodId, pragProcenta },
            () => controlling.GetRollingAnomaliesAsync(firmaId, periodId, pragProcenta, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.ReviewAnomaly))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "oznaci_anomaliju_pregledanom", ReadOnly = false, Title = "Evidentiraj pregled anomalije")]
    [Description("Upisuje status pregleda (Open, Reviewed, Dismissed) i komentar računovođe/kontrolera za detektovanu anomaliju.")]
    public Task<string> OznaciAnomalijuPregledanom(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Jedinstvena oznaka anomalije (AnomalyKey).")] string oznakaAnomalije,
        [Description("Status: Open, Reviewed ili Dismissed.")] AnomalyReviewStatus status,
        [Description("Komentar ili obrazloženje pregleda.")] string? komentar = null,
        CancellationToken ct = default) =>
        runner.RunAsync("oznaci_anomaliju_pregledanom", new { firmaId, periodId, oznakaAnomalije, status },
            () => controlling.ReviewAnomalyAsync(new ReviewAnomalyRequest(firmaId, periodId, oznakaAnomalije, status, komentar), ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetExecutiveKpis))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "executive_kpi_semafori", ReadOnly = true, Title = "Executive KPI Dashboard sa semaforima")]
    [Description("Računa ključne pokazatelje likvidnosti (Current/Quick Ratio, NWC), zaduženosti (Neto dug / EBITDA, Debt-to-Equity) i profitabilnosti (ROE, ROA, marže) sa semaforima zeleno/žuto/crveno.")]
    public Task<string> ExecutiveKpiSemafori(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni uporedni fiskalni period (GUID).")] Guid? uporedniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("executive_kpi_semafori", new { firmaId, periodId, uporedniPeriodId },
            () => controlling.GetExecutiveKpisAsync(firmaId, periodId, uporedniPeriodId, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetKpiThresholds))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "kpi_semafor_pragovi", ReadOnly = true, Title = "Pragovi semafora za Executive KPI")]
    [Description("Vraća aktivne pragove (zeleno/žuto/crveno) za Executive KPI pokazatelje odabrane firme.")]
    public Task<string> KpiSemaforPragovi(
        [Description("Id firme (GUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("kpi_semafor_pragovi", new { firmaId },
            () => controlling.GetKpiThresholdsAsync(firmaId, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.SaveKpiThresholds))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "podesi_kpi_pragove", ReadOnly = false, Title = "Podesi pragove KPI semafora")]
    [Description("Snima prilagođene zelene i žute pragove semafora za Executive KPI pokazatelje firme.")]
    public Task<string> PodesiKpiPragove(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Lista pragova za KPI metrike.")] IReadOnlyList<KpiThresholdUpdateItem> pragovi,
        CancellationToken ct = default) =>
        runner.RunAsync("podesi_kpi_pragove", new { firmaId, count = pragovi.Count },
            () => controlling.SaveKpiThresholdsAsync(new SaveKpiThresholdsRequest(firmaId, pragovi), ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetWorkingCapital))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "obrtni_kapital_ccc", ReadOnly = true, Title = "Obrtni kapital i Cash Conversion Cycle (CCC)")]
    [Description("Izračunava DSO, DIO, DPO, CCC = DSO + DIO − DPO, Neto i Operativni obrtni kapital te prilaže FIFO starosnu strukturu potraživanja i obaveza.")]
    public Task<string> ObrtniKapitalCcc(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrtni_kapital_ccc", new { firmaId, periodId },
            () => controlling.GetWorkingCapitalAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.ListDimensions))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "dimenzije_centri", ReadOnly = true, Title = "Šifarnik profitnih/troškovnih centara i projekata")]
    [Description("Vraća definisane profitne centre, troškovne centre i projekte firme.")]
    public Task<string> DimenzijeCentri(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opcioni tip dimenzije: ProfitCenter, CostCenter ili Project.")] DimensionType? tip = null,
        CancellationToken ct = default) =>
        runner.RunAsync("dimenzije_centri", new { firmaId, tip },
            () => controlling.ListDimensionsAsync(firmaId, tip, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.UpsertDimension))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "sacuvaj_dimenziju_centar", ReadOnly = false, Title = "Dodaj ili izmijeni profitni/troškovni centar")]
    [Description("Kreira ili ažurira profitni centar, troškovni centar ili projekat (uključujući broj zaposlenih i oznaku overhead centra).")]
    public Task<string> SacuvajDimenzijuCentar(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Tip dimenzije: ProfitCenter, CostCenter ili Project.")] DimensionType tip,
        [Description("Šifra centra/projekta (npr. PC-SA, MT-UPR).")] string sifra,
        [Description("Naziv centra/projekta.")] string naziv,
        [Description("Opcioni broj zaposlenih (za alokaciju overhead-a).")] decimal? brojZaposlenih = null,
        [Description("Da li je ovo zajednički (overhead) troškovni centar.")] bool jeOverhead = false,
        [Description("Da li je aktivan.")] bool aktivan = true,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_dimenziju_centar", new { firmaId, tip, sifra, naziv },
            () => controlling.UpsertDimensionAsync(new UpsertDimensionRequest(firmaId, tip, sifra, naziv, brojZaposlenih, jeOverhead, aktivan), ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.DeleteDimension))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "obrisi_dimenziju_centar", ReadOnly = false, Destructive = true, Title = "Obriši profitni/troškovni centar")]
    [Description("Briše dimenziju (profitni centar, troškovni centar ili projekat) iz šifarnika firme.")]
    public Task<string> ObrisiDimenzijuCentar(
        [Description("Id dimenzije (GUID).")] Guid dimenzijaId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_dimenziju_centar", new { dimenzijaId }, async () =>
        {
            await controlling.DeleteDimensionAsync(dimenzijaId, ct);
            return new { obrisano = true, dimenzijaId };
        }, ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.ListAllocationRules))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "pravila_alokacije_overhead", ReadOnly = true, Title = "Pravila alokacije zajedničkih troškova")]
    [Description("Vraća pravila raspodjele zajedničkih troškova uprave/administracije (Overhead) na profitne centre.")]
    public Task<string> PravilaAlokacijeOverhead(
        [Description("Id firme (GUID).")] Guid firmaId,
        CancellationToken ct = default) =>
        runner.RunAsync("pravila_alokacije_overhead", new { firmaId },
            () => controlling.ListAllocationRulesAsync(firmaId, ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.UpsertAllocationRule))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "sacuvaj_pravilo_alokacije", ReadOnly = false, Title = "Sačuvaj pravilo alokacije zajedničkih troškova")]
    [Description("Kreira ili mijenja pravilo raspodjele zajedničkih troškova (RevenueShare, Headcount ili FixedPercentage).")]
    public Task<string> SacuvajPraviloAlokacije(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Naziv pravila alokacije.")] string naziv,
        [Description("Metod raspodjele: RevenueShare, Headcount ili FixedPercentage.")] OverheadAllocationMethod metod,
        [Description("Opcioni Id postojećeg pravila za izmjenu.")] Guid? praviloId = null,
        [Description("Opciona šifra izvornog troškovnog centra (npr. MT-UPR).")] string? izvorniCentar = null,
        [Description("Opcioni prefiksi konta izvora odvojeni zarezom (npr. '52,53,55').")] string? izvorniPrefiksiKonta = null,
        [Description("Opcione fiksne težine po šifri profitnog centra (za FixedPercentage).")] Dictionary<string, decimal>? fiksniKljucevi = null,
        [Description("Da li je pravilo aktivno.")] bool aktivno = true,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_pravilo_alokacije", new { firmaId, naziv, metod },
            () => controlling.UpsertAllocationRuleAsync(
                new UpsertAllocationRuleRequest(praviloId, firmaId, naziv, izvorniCentar, izvorniPrefiksiKonta, metod, fiksniKljucevi, aktivno), ct), ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.DeleteAllocationRule))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "obrisi_pravilo_alokacije", ReadOnly = false, Destructive = true, Title = "Obriši pravilo alokacije")]
    [Description("Briše pravilo alokacije zajedničkih troškova.")]
    public Task<string> ObrisiPraviloAlokacije(
        [Description("Id pravila alokacije (GUID).")] Guid praviloId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_pravilo_alokacije", new { praviloId }, async () =>
        {
            await controlling.DeleteAllocationRuleAsync(praviloId, ct);
            return new { obrisano = true, praviloId };
        }, ct);

    [McpMirrors(typeof(ControllingController), nameof(ControllingController.GetPnlByDimension))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "pnl_po_profitnim_centrima", ReadOnly = true, Title = "P&L matrica po profitnim/troškovnim centrima")]
    [Description("Računa profitabilnost po profitnim centrima, troškovnim centrima ili projektima sa opcijom alokacije zajedničkih troškova (Overhead).")]
    public Task<string> PnlPoProfitnimCentrima(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Tip dimenzije: ProfitCenter, CostCenter ili Project.")] DimensionType tip = DimensionType.ProfitCenter,
        [Description("Primijeni alokaciju zajedničkih troškova na profitne centre.")] bool primijeniAlokaciju = true,
        [Description("Opcioni mjesec (1–12).")] int? mjesec = null,
        CancellationToken ct = default) =>
        runner.RunAsync("pnl_po_profitnim_centrima", new { firmaId, periodId, tip, primijeniAlokaciju, mjesec },
            () => controlling.GetPnlByDimensionAsync(firmaId, periodId, tip, primijeniAlokaciju, mjesec, ct), ct);
}
