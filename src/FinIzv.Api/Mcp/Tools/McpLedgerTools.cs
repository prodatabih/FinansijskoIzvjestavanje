using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpLedgerTools(McpToolRunner runner, LedgerService ledger)
{
    [McpMirrors(typeof(LedgerController), nameof(LedgerController.Query))]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    [McpServerTool(Name = "kartica_konta", ReadOnly = true, Title = "Analitička kartica konta")]
    [Description("Vraća stavke analitičke kartice konta (partner, datum knjiženja/valute, broj naloga, opis, duguje, potražuje, saldo). Datumi su u ISO formatu yyyy-MM-dd.")]
    public Task<string> KarticaKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        [Description("Opcioni konto ili prefiks konta (npr. '211', '4320').")] string? konto = null,
        [Description("Opcioni početni datum knjiženja (ISO yyyy-MM-dd).")] DateOnly? od = null,
        [Description("Opcioni završni datum knjiženja (ISO yyyy-MM-dd).")] DateOnly? @do = null,
        [Description("Opcioni dio naziva partnera.")] string? partner = null,
        [Description("Maksimalan broj redova (1–500).")] int limit = 200,
        CancellationToken ct = default) =>
        runner.RunAsync("kartica_konta", new { firmaId, periodId, konto, od, @do, partner, limit },
            () => ledger.QueryEntriesAsync(firmaId, periodId, konto, od, @do, partner, limit, ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.Aging))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "starosna_struktura", ReadOnly = true, Title = "Starosna struktura (Aging)")]
    [Description("Deterministički obračunava starosnu strukturu potraživanja (Receivables) ili obaveza (Payables) po razredima 0–30, 31–60, 61–90 i 90+ dana.")]
    public Task<string> StarosnaStruktura(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Strana: Receivables (kupci) ili Payables (dobavljači).")] string strana = "Receivables",
        [Description("Opcioni referentni datum presjeka (ISO yyyy-MM-dd).")] DateOnly? naDatum = null,
        CancellationToken ct = default) =>
        runner.RunAsync("starosna_struktura", new { firmaId, periodId, strana, naDatum },
            () => ledger.ComputeAgingAsync(firmaId, periodId, strana, naDatum, ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.TopPartners))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "top_partneri", ReadOnly = true, Title = "Top 10 kupaca ili dobavljača")]
    [Description("Vraća determinističku listu najvećih kupaca (Customers) ili dobavljača (Suppliers) iz analitičkih kartica konta.")]
    public Task<string> TopPartneri(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Strana: Customers ili Suppliers.")] string strana = "Customers",
        [Description("Broj partnera (1–50, podrazumijevano 10).")] int top = 10,
        CancellationToken ct = default) =>
        runner.RunAsync("top_partneri", new { firmaId, periodId, strana, top },
            () => ledger.GetTopPartnersAsync(firmaId, periodId, strana, top, ct), ct);

    [McpMirrors(typeof(LedgerController), nameof(LedgerController.ImportRows))]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    [McpServerTool(Name = "uvezi_karticu_konta", ReadOnly = false, Title = "Uvezi karticu konta")]
    [Description("Uvozi stavke analitičke kartice konta za otvoreni period. Prije poziva pokaži korisniku firmu, period i broj knjiženja i traži izričitu potvrdu.")]
    public Task<string> UveziKarticuKonta(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Naziv izvora/fajla.")] string nazivFajla,
        [Description("Lista knjiženja kartice konta.")] IReadOnlyList<ParsedLedgerRow> stavke,
        [Description("Zamijeni postojeće stavke za ista konta u periodu (podrazumijevano true).")] bool zamijeniPostojece = true,
        [Description("Ako je true, glavna knjiga sadrži početno stanje pa aplikacija automatski generiše mjesečne i godišnji bruto bilans.")] bool ukljucujePocetnoStanje = false,
        CancellationToken ct = default) =>
        runner.RunAsync("uvezi_karticu_konta", new { firmaId, periodId, nazivFajla, brojStavki = stavke.Count, zamijeniPostojece, ukljucujePocetnoStanje },
            () => ledger.ImportRowsAsync(new ImportLedgerRowsRequest(firmaId, periodId, nazivFajla, zamijeniPostojece, stavke, ukljucujePocetnoStanje), ct), ct);
}
