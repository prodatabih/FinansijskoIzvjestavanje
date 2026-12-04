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
public sealed class McpBudgetTools(McpToolRunner runner, BudgetAndForecastService budgets)
{
    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.ListBudgets))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "budzeti_lista", ReadOnly = true, Title = "Lista verzija budžeta")]
    [Description("Vraća listu verzija budžeta i reforecast planova za firmu (opciono za zadatu fiskalnu godinu).")]
    public Task<string> BudzetiLista(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opciona fiskalna godina.")] int? godina = null,
        CancellationToken ct = default) =>
        runner.RunAsync("budzeti_lista", new { firmaId, godina },
            () => budgets.ListBudgetsAsync(firmaId, godina, ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.GetBudget))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "budzet_detalji", ReadOnly = true, Title = "Detalji verzije budžeta")]
    [Description("Vraća sve mjesečne stavke (Jan–Dec) odabrane verzije budžeta.")]
    public Task<string> BudzetDetalji(
        [Description("Id verzije budžeta (GUID).")] Guid budzetId,
        CancellationToken ct = default) =>
        runner.RunAsync("budzet_detalji", new { budzetId },
            () => budgets.GetBudgetAsync(budzetId, ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.CreateBudget))]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    [McpServerTool(Name = "kreiraj_budzet", ReadOnly = false, Title = "Kreiraj novu verziju budžeta")]
    [Description("Kreira novu verziju godišnjeg budžeta ili reforecast plana za firmu i fiskalnu godinu.")]
    public Task<string> KreirajBudzet(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina (npr. 2026).")] int godina,
        [Description("Naziv verzije (npr. 'Originalni budžet 2026').")] string naziv,
        [Description("Tip verzije: Budget ili Reforecast.")] BudgetVersionType tip = BudgetVersionType.Budget,
        CancellationToken ct = default) =>
        runner.RunAsync("kreiraj_budzet", new { firmaId, godina, naziv, tip },
            () => budgets.CreateBudgetAsync(new CreateBudgetRequest(firmaId, godina, naziv, tip), ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.UpsertBudgetLines))]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    [McpServerTool(Name = "azuriraj_stavke_budzeta", ReadOnly = false, Title = "Unesi ili ažuriraj stavke budžeta")]
    [Description("Upisuje mjesečne iznose (M01–M12) ili godišnji iznos sa automatskom raspodjelom po P&L kategorijama ili sintetičkim kontima.")]
    public Task<string> AzurirajStavkeBudzeta(
        [Description("Id verzije budžeta (GUID).")] Guid budzetId,
        [Description("Lista stavki budžeta.")] IReadOnlyList<BudgetLineInputDto> stavke,
        [Description("Ako je true, zamjenjuje sve postojeće stavke u verziji.")] bool zamijeniSve = false,
        CancellationToken ct = default) =>
        runner.RunAsync("azuriraj_stavke_budzeta", new { budzetId, count = stavke.Count, zamijeniSve },
            () => budgets.UpsertBudgetLinesAsync(new UpsertBudgetLinesRequest(budzetId, zamijeniSve, stavke), ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.ApproveBudget))]
    [HasPermission(Permissions.BudgetsAssignedApprove)]
    [McpServerTool(Name = "odobri_budzet", ReadOnly = false, Title = "Odobri i zaključaj verziju budžeta")]
    [Description("Odobrava i aktivira verziju budžeta (zaključava izmjene nad tom verzijom).")]
    public Task<string> OdobriBudzet(
        [Description("Id verzije budžeta (GUID).")] Guid budzetId,
        CancellationToken ct = default) =>
        runner.RunAsync("odobri_budzet", new { budzetId },
            () => budgets.ApproveBudgetAsync(budzetId, ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.DeleteBudget))]
    [HasPermission(Permissions.BudgetsAssignedWrite)]
    [McpServerTool(Name = "obrisi_budzet", ReadOnly = false, Destructive = true, Title = "Obriši verziju budžeta")]
    [Description("Trajno briše verziju budžeta i sve njene mjesečne stavke.")]
    public Task<string> ObrisiBudzet(
        [Description("Id verzije budžeta (GUID).")] Guid budzetId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_budzet", new { budzetId }, async () =>
        {
            await budgets.DeleteBudgetAsync(budzetId, ct);
            return new { obrisano = true, budzetId };
        }, ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.GetVariance))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "analiza_odstupanja_plan_ostvarenje", ReadOnly = true, Title = "Analiza odstupanja Plan vs. Ostvarenje")]
    [Description("Deterministički poredi stvarno ostvarenje sa budžetom (mjesečno, YTD ili godišnje) uz apsolutno i procentualno odstupanje.")]
    public Task<string> AnalizaOdstupanjaPlanOstvarenje(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina.")] int godina,
        [Description("Opcioni Id verzije budžeta.")] Guid? budzetId = null,
        [Description("Opseg: Month, YTD ili FullYear.")] string opseg = "YTD",
        [Description("Opcioni mjesec (1–12) za Month ili YTD.")] int? mjesec = null,
        CancellationToken ct = default) =>
        runner.RunAsync("analiza_odstupanja_plan_ostvarenje", new { firmaId, godina, budzetId, opseg, mjesec },
            () => budgets.GetVarianceAnalysisAsync(firmaId, godina, budzetId, opseg, mjesec, ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.GetRollingForecast))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "reforecast_kraj_godine", ReadOnly = true, Title = "Rolling Forecast (YTD + Plan do kraja godine)")]
    [Description("Spaja ostvarene mjesece (Actual YTD) sa planom za ostatak godine i računa projekciju kraja godine naspram originalnog budžeta i prošle godine.")]
    public Task<string> ReforecastKrajGodine(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Fiskalna godina.")] int godina,
        [Description("Opcioni zadnji ostvareni mjesec (1–12).")] int? ostvarenoDoMjeseca = null,
        [Description("Opcioni Id verzije budžeta/reforecasta.")] Guid? budzetId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("reforecast_kraj_godine", new { firmaId, godina, ostvarenoDoMjeseca, budzetId },
            () => budgets.GetRollingForecastAsync(firmaId, godina, ostvarenoDoMjeseca, budzetId, ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.SimulateWhatIf))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "simulacija_sta_ako", ReadOnly = true, Title = "Šta-ako (What-If) simulacija")]
    [Description("Deterministički simulira uticaj promjene prihoda, COGS-a, plata, OPEX-a te DSO/DPO/DIO dana na EBITDA, neto dobit i projekciju gotovine.")]
    public Task<string> SimulacijaStaAko(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id baznog fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Promjena prihoda u % (npr. -10 za pad od 10%).")] decimal promjenaPrihodaPct = 0m,
        [Description("Promjena nabavnih cijena/COGS u %.")] decimal promjenaCogsPct = 0m,
        [Description("Promjena troškova plata u % (npr. +5).")] decimal promjenaPlataPct = 0m,
        [Description("Promjena ostalog OPEX-a u %.")] decimal promjenaOpexPct = 0m,
        [Description("Promjena dana naplate DSO (npr. +10 dana).")] decimal promjenaDsoDana = 0m,
        [Description("Promjena dana plaćanja DPO (npr. +5 dana).")] decimal promjenaDpoDana = 0m,
        [Description("Promjena dana zaliha DIO.")] decimal promjenaDioDana = 0m,
        [Description("Stopa poreza na dobit u % (podrazumijevano 10%).")] decimal stopaPorezaPct = 10m,
        CancellationToken ct = default)
    {
        var p = new WhatIfParametersDto(promjenaPrihodaPct, promjenaCogsPct, promjenaPlataPct, promjenaOpexPct, promjenaDsoDana, promjenaDpoDana, promjenaDioDana, stopaPorezaPct);
        return runner.RunAsync("simulacija_sta_ako", new { firmaId, periodId, p },
            () => budgets.SimulateWhatIfAsync(firmaId, periodId, p, ct), ct);
    }

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.ListScenarios))]
    [HasPermission(Permissions.ControllingAssignedRead)]
    [McpServerTool(Name = "sacuvani_scenariji", ReadOnly = true, Title = "Lista sačuvanih Šta-ako scenarija")]
    [Description("Vraća sačuvane What-If simulacione scenarije za firmu.")]
    public Task<string> SacuvaniScenariji(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvani_scenariji", new { firmaId, periodId },
            () => budgets.ListScenariosAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.SaveScenario))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "sacuvaj_sta_ako_scenario", ReadOnly = false, Title = "Sačuvaj Šta-ako scenario")]
    [Description("Izvršava i snima What-If simulacioni scenario (npr. 'Stresni scenario -10% prihoda').")]
    public Task<string> SacuvajStaAkoScenario(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id baznog fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Naziv scenarija.")] string naziv,
        [Description("Opcioni opis scenarija.")] string? opis = null,
        [Description("Promjena prihoda u %.")] decimal promjenaPrihodaPct = 0m,
        [Description("Promjena COGS u %.")] decimal promjenaCogsPct = 0m,
        [Description("Promjena plata u %.")] decimal promjenaPlataPct = 0m,
        [Description("Promjena ostalog OPEX-a u %.")] decimal promjenaOpexPct = 0m,
        [Description("Promjena DSO u danima.")] decimal promjenaDsoDana = 0m,
        [Description("Promjena DPO u danima.")] decimal promjenaDpoDana = 0m,
        [Description("Promjena DIO u danima.")] decimal promjenaDioDana = 0m,
        [Description("Stopa poreza u %.")] decimal stopaPorezaPct = 10m,
        CancellationToken ct = default)
    {
        var p = new WhatIfParametersDto(promjenaPrihodaPct, promjenaCogsPct, promjenaPlataPct, promjenaOpexPct, promjenaDsoDana, promjenaDpoDana, promjenaDioDana, stopaPorezaPct);
        return runner.RunAsync("sacuvaj_sta_ako_scenario", new { firmaId, periodId, naziv },
            () => budgets.SaveScenarioAsync(new SaveWhatIfScenarioRequest(firmaId, periodId, naziv, opis, p), ct), ct);
    }

    [McpMirrors(typeof(BudgetsController), nameof(BudgetsController.DeleteScenario))]
    [HasPermission(Permissions.ControllingAssignedWrite)]
    [McpServerTool(Name = "obrisi_sta_ako_scenario", ReadOnly = false, Destructive = true, Title = "Obriši Šta-ako scenario")]
    [Description("Briše sačuvani What-If scenario.")]
    public Task<string> ObrisiStaAkoScenario(
        [Description("Id scenarija (GUID).")] Guid scenarioId,
        CancellationToken ct = default) =>
        runner.RunAsync("obrisi_sta_ako_scenario", new { scenarioId }, async () =>
        {
            await budgets.DeleteScenarioAsync(scenarioId, ct);
            return new { obrisano = true, scenarioId };
        }, ct);
}
