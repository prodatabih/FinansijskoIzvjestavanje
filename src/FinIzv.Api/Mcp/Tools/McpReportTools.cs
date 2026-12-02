using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpReportTools(McpToolRunner runner, AccountingEngineService engine)
{
    [McpMirrors(typeof(ReportsController), nameof(ReportsController.Compute))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "finansijski_izvjestaj", ReadOnly = true, Title = "Finansijski izvještaj")]
    [Description("Deterministički izračunava Bilans stanja (BalanceSheet) ili Bilans uspjeha (IncomeStatement) za firmu i period, sa opcionim uporednim periodom, provjerom ravnoteže Aktiva=Pasiva i razradom po kontima u valuti firme.")]
    public Task<string> FinansijskiIzvjestaj(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Tip izvještaja: BalanceSheet ili IncomeStatement.")] StatementType tipIzvjestaja,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("finansijski_izvjestaj", new { firmaId, periodId, tipIzvjestaja, uporedniPeriodId },
            () => engine.ComputeStatementAsync(firmaId, periodId, tipIzvjestaja, uporedniPeriodId, ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.ListSnapshots))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "sacuvani_izvjestaji", ReadOnly = true, Title = "Sačuvani izvještaji")]
    [Description("Vraća listu sačuvanih verzionisanih nacrta i finalizovanih finansijskih izvještaja za firmu.")]
    public Task<string> SacuvaniIzvjestaji(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Opcioni Id fiskalnog perioda (GUID).")] Guid? periodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvani_izvjestaji", new { firmaId, periodId },
            () => engine.ListSnapshotsAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.GenerateDraft))]
    [HasPermission(Permissions.ReportsAssignedGenerate)]
    [McpServerTool(Name = "generisi_izvjestaj", ReadOnly = false, Title = "Sačuvaj nacrt izvještaja")]
    [Description("Kreira novu verzionisanu kopiju (nacrt) deterministički izračunatog izvještaja za firmu i period. Prije poziva pokaži korisniku firmu, period i tip izvještaja i traži izričitu potvrdu.")]
    public Task<string> GenerisiIzvjestaj(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Tip izvještaja: BalanceSheet ili IncomeStatement.")] StatementType tipIzvjestaja,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("generisi_izvjestaj", new { firmaId, periodId, tipIzvjestaja, uporedniPeriodId },
            () => engine.CreateDraftSnapshotAsync(new GenerateSnapshotRequest(firmaId, periodId, tipIzvjestaja, uporedniPeriodId), ct), ct);

    [McpMirrors(typeof(ReportsController), nameof(ReportsController.Finalize))]
    [HasPermission(Permissions.ReportsAssignedApprove)]
    [McpServerTool(Name = "finalizuj_izvjestaj", ReadOnly = false, Title = "Finalizuj izvještaj")]
    [Description("Odobrava i finalizuje nacrt izvještaja (blokirano ako postoje nemapirana konta ili Aktiva != Pasiva). Prije poziva pokaži korisniku izvještaj i traži izričitu potvrdu.")]
    public Task<string> FinalizujIzvjestaj(
        [Description("Id sačuvanog izvještaja (GUID).")] Guid izvjestajId,
        CancellationToken ct = default) =>
        runner.RunAsync("finalizuj_izvjestaj", new { izvjestajId }, () => engine.FinalizeSnapshotAsync(izvjestajId, ct), ct);
}
