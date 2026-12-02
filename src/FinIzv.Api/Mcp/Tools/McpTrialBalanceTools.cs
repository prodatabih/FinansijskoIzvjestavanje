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
public sealed class McpTrialBalanceTools(McpToolRunner runner, TrialBalanceService trialBalance)
{
    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.GetActive))]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    [McpServerTool(Name = "bruto_bilans", ReadOnly = true, Title = "Bruto bilans")]
    [Description("Vraća aktivni bruto bilans (sažetak ravnoteže, upozorenja i stavke konta u valuti firme) za firmu i fiskalni period. Opciono filtrira po prefiksu konta i nul-saldima.")]
    public Task<string> BrutoBilans(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni prefiks konta (npr. '20', '432', '60').")] string? prefiksKonta = null,
        [Description("Uključi konta sa zaključnim saldom 0 (podrazumijevano true).")] bool ukljuciNulSalda = true,
        CancellationToken ct = default) =>
        runner.RunAsync("bruto_bilans", new { firmaId, periodId, prefiksKonta, ukljuciNulSalda },
            () => trialBalance.GetActiveAsync(firmaId, periodId, prefiksKonta, ukljuciNulSalda, ct), ct);

    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.ListImports))]
    [HasAnyPermission(Permissions.ImportsAssignedRead, Permissions.ImportsAllRead)]
    [McpServerTool(Name = "uvozi_bruto_bilansa", ReadOnly = true, Title = "Istorija uvoza bruto bilansa")]
    [Description("Vraća istoriju svih verzija uvezenih bruto bilansa za firmu i period sa statusom ravnoteže i validacije.")]
    public Task<string> UvoziBrutoBilansa(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("uvozi_bruto_bilansa", new { firmaId, periodId },
            () => trialBalance.ListImportsAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(TrialBalanceController), nameof(TrialBalanceController.ImportRows))]
    [HasAnyPermission(Permissions.ImportsAssignedWrite, Permissions.ImportsAllWrite)]
    [McpServerTool(Name = "uvezi_bruto_bilans", ReadOnly = false, Title = "Uvezi bruto bilans")]
    [Description("Uvozi novu verziju bruto bilansa za otvoreni period i automatski provjerava ravnotežu. Prije poziva pokaži korisniku firmu, period, broj konta i sume i traži izričitu potvrdu.")]
    public Task<string> UveziBrutoBilans(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Naziv izvora/fajla (npr. bruto_2025.csv).")] string nazivFajla,
        [Description("Lista stavki bruto bilansa (AccountCode, AccountName, OpenDebit, OpenCredit, PeriodDebit, PeriodCredit, CloseDebit, CloseCredit).")] IReadOnlyList<ParsedTrialBalanceRow> stavke,
        [Description("Način uvoza: Cumulative ili Periodic.")] TrialBalanceImportMode nacin = TrialBalanceImportMode.Cumulative,
        CancellationToken ct = default) =>
        runner.RunAsync("uvezi_bruto_bilans", new { firmaId, periodId, nazivFajla, brojStavki = stavke.Count, nacin },
            () => trialBalance.ImportRowsAsync(new ImportTrialBalanceRowsRequest(firmaId, periodId, nazivFajla, nacin, stavke), ct), ct);
}
