using FinIzv.Application.Engine;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Abstractions;

public sealed record ParsedBudgetLineRow(
    BudgetTargetType TargetType,
    string TargetCode,
    string TargetLabel,
    string? DimensionCode,
    decimal M01, decimal M02, decimal M03, decimal M04,
    decimal M05, decimal M06, decimal M07, decimal M08,
    decimal M09, decimal M10, decimal M11, decimal M12);

public sealed record BoardPackDataDto(
    ExecutiveKpiDashboardDto ExecutiveKpis,
    ManagementPnlResultDto ManagementPnl,
    CostWaterfallResultDto CostWaterfall,
    WorkingCapitalDto WorkingCapital,
    IReadOnlyList<EnhancedAnomalyDto> Anomalies,
    DateTimeOffset GeneratedAt);

/// <summary>
/// Parsira XLSX/CSV fajlove godišnjeg ili 12-mjesečnog budžeta.
/// </summary>
public interface IBudgetFileParser
{
    IReadOnlyList<ParsedBudgetLineRow> Parse(Stream fileStream, string fileName);
}

/// <summary>
/// Izvoz kompletnog Board Pack izvještaja (Executive KPI semafori, Upravljački P&amp;L, CCC/Aging, Anomalije) u PDF i XLSX.
/// </summary>
public interface IBoardPackExporter
{
    byte[] ExportBoardPackPdf(BoardPackDataDto pack);
    byte[] ExportBoardPackXlsx(BoardPackDataDto pack);
}
