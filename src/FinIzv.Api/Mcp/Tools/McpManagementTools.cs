using System.ComponentModel;
using FinIzv.Api.Controllers;
using FinIzv.Application.Services;
using FinIzv.Domain.Security;
using FinIzv.Infrastructure.Security;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp.Tools;

[McpServerToolType]
public sealed class McpManagementTools(McpToolRunner runner, ManagementReportingService management)
{
    [McpMirrors(typeof(ManagementController), nameof(ManagementController.GetMonthlyOverview))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "mjesecni_pregled", ReadOnly = true, Title = "VIP mjesečni pregled poslovanja")]
    [Description("Vraća kompletan deterministički mjesečni menadžerski pregled (KPI kartice, struktura troškova, starosna struktura, Top 10 partnera, anomalije i izvršni sažetak).")]
    public Task<string> MjesecniPregled(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("mjesecni_pregled", new { firmaId, periodId, uporedniPeriodId },
            () => management.GetMonthlyOverviewAsync(firmaId, periodId, uporedniPeriodId, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.GetKpis))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "pokazatelji_poslovanja", ReadOnly = true, Title = "Finansijski pokazatelji (KPI)")]
    [Description("Deterministički izračunava prihode, rashode, bruto maržu (%), EBITDA, neto rezultat, gotovinu, likvidnost, zaduženost (%), DSO (dani) i DPO (dani).")]
    public Task<string> PokazateljiPoslovanja(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("pokazatelji_poslovanja", new { firmaId, periodId, uporedniPeriodId },
            () => management.GetKpisAsync(firmaId, periodId, uporedniPeriodId, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.DetectAnomalies))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "anomalije_knjizenja", ReadOnly = true, Title = "Detekcija anomalija")]
    [Description("Pokreće determinističke provjere nelogičnih salda, velikih odstupanja (iznad pragProcenat) i rizika likvidnosti.")]
    public Task<string> AnomalijeKnjizenja(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        [Description("Prag odstupanja u procentima (podrazumijevano 30).")] decimal pragProcenat = 30m,
        CancellationToken ct = default) =>
        runner.RunAsync("anomalije_knjizenja", new { firmaId, periodId, uporedniPeriodId, pragProcenat },
            () => management.DetectAnomaliesAsync(firmaId, periodId, uporedniPeriodId, pragProcenat, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.GetCashFlow))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "novcani_tokovi", ReadOnly = true, Title = "Izvještaj o novčanim tokovima (Cash Flow)")]
    [Description("Deterministički obračunava Izvještaj o novčanim tokovima (metoda: indirect ili direct) sa automatskim usklađenjem sa pozicijom gotovine u Bilansu stanja.")]
    public Task<string> NovcaniTokovi(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Metoda: indirect (podrazumijevano) ili direct.")] string metoda = "indirect",
        [Description("Opcioni Id prethodnog perioda za početna stanja (GUID).")] Guid? prethodniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("novcani_tokovi", new { firmaId, periodId, metoda, prethodniPeriodId },
            () => management.GetCashFlowAsync(firmaId, periodId, metoda, prethodniPeriodId, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.GetEquityChanges))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "promjene_na_kapitalu", ReadOnly = true, Title = "Izvještaj o promjenama na kapitalu")]
    [Description("Deterministički izračunava matricu kretanja kapitala (osnovni kapital, rezerve, neraspoređena dobit, gubitak, tekući rezultat).")]
    public Task<string> PromjeneNaKapitalu(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni Id prethodnog perioda (GUID).")] Guid? prethodniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("promjene_na_kapitalu", new { firmaId, periodId, prethodniPeriodId },
            () => management.GetEquityChangesAsync(firmaId, periodId, prethodniPeriodId, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.GetNotes))]
    [HasPermission(Permissions.ReportsAssignedRead)]
    [McpServerTool(Name = "biljeske_uz_fi", ReadOnly = true, Title = "Bilješke uz finansijske izvještaje")]
    [Description("Vraća zadnju verziju nacrta ili odobrenih Bilješki uz finansijske izvještaje za firmu i period.")]
    public Task<string> BiljeskeUzFi(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        CancellationToken ct = default) =>
        runner.RunAsync("biljeske_uz_fi", new { firmaId, periodId },
            () => management.GetLatestNotesAsync(firmaId, periodId, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.GenerateNotes))]
    [HasPermission(Permissions.ReportsAssignedGenerate)]
    [McpServerTool(Name = "generisi_biljeske", ReadOnly = false, Title = "Generiši nacrt Bilješki uz FI")]
    [Description("Generiše novu verziju nacrta Bilješki uz finansijske izvještaje spajanjem poslovne politike i determinističkih bilansa. Prije poziva pokaži korisniku firmu i period i traži izričitu potvrdu.")]
    public Task<string> GenerisiBiljeske(
        [Description("Id firme (GUID).")] Guid firmaId,
        [Description("Id fiskalnog perioda (GUID).")] Guid periodId,
        [Description("Opcioni Id uporednog perioda (GUID).")] Guid? uporedniPeriodId = null,
        CancellationToken ct = default) =>
        runner.RunAsync("generisi_biljeske", new { firmaId, periodId, uporedniPeriodId },
            () => management.GenerateNotesDraftAsync(firmaId, periodId, uporedniPeriodId, ct), ct);

    [McpMirrors(typeof(ManagementController), nameof(ManagementController.UpdateNotes))]
    [HasPermission(Permissions.ReportsAssignedGenerate)]
    [McpServerTool(Name = "sacuvaj_biljeske", ReadOnly = false, Title = "Sačuvaj izmjenu Bilješki uz FI")]
    [Description("Ažurira sadržaj nacrta Bilješki uz FI i opciono ga označava kao odobren. Prije poziva pokaži korisniku izmjene i traži izričitu potvrdu.")]
    public Task<string> SacuvajBiljeske(
        [Description("Id zapisa Bilješki (GUID).")] Guid biljeskeId,
        [Description("Novi Markdown sadržaj Bilješki.")] string sadrzaj,
        [Description("Označi kao odobrene (podrazumijevano false).")] bool odobri = false,
        CancellationToken ct = default) =>
        runner.RunAsync("sacuvaj_biljeske", new { biljeskeId, duzina = sadrzaj.Length, odobri },
            () => management.UpdateNotesAsync(biljeskeId, new SaveNotesRequest(sadrzaj, odobri), ct), ct);
}
