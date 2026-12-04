using FinIzv.Application.Services;

namespace FinIzv.Application.Abstractions;

public sealed record ParsedLedgerRow(
    string AccountCode,
    DateOnly PostingDate,
    DateOnly? DocumentDate,
    DateOnly? DueDate,
    string DocumentNumber,
    string? PartnerId,
    string? PartnerName,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    string? CostCenter = null,
    string? ProfitCenter = null,
    string? ProjectCode = null);

/// <summary>
/// Ekstrahuje sirovi tekst iz PDF, DOCX, MD i TXT dokumenata poslovne politike.
/// </summary>
public interface IDocumentTextExtractor
{
    string ExtractText(Stream fileStream, string fileName);
}

/// <summary>
/// Parsira analitičke kartice konta iz XLSX i CSV fajlova.
/// </summary>
public interface ILedgerFileParser
{
    IReadOnlyList<ParsedLedgerRow> Parse(Stream fileStream, string fileName, string delimiter = ";", string decimalSeparator = ",");
}

/// <summary>
/// Izvoz FIA/APIF XML/JSON formata i brendiranog VIP mjesečnog pregleda u PDF/XLSX.
/// </summary>
public interface IPhase2Exporter
{
    byte[] ExportAgencyXml(FinancialStatementResult statement, string statusLabel);
    byte[] ExportAgencyJson(FinancialStatementResult statement, string statusLabel);
    byte[] ExportMonthlyDashboardXlsx(MonthlyOverviewDto dashboard);
    byte[] ExportMonthlyDashboardPdf(MonthlyOverviewDto dashboard);
}
