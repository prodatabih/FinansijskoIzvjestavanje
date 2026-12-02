using FinIzv.Application.Services;

namespace FinIzv.Application.Abstractions;

public sealed record TrialBalanceColumnMap(
    string AccountCode = "Konto",
    string AccountName = "Naziv konta",
    string? OpenDebit = "Početno stanje D",
    string? OpenCredit = "Početno stanje P",
    string? PeriodDebit = "Promet perioda D",
    string? PeriodCredit = "Promet perioda P",
    string? CloseDebit = "Zaključni saldo D",
    string? CloseCredit = "Zaključni saldo P");

public sealed record ParsedTrialBalanceRow(
    string AccountCode,
    string AccountName,
    decimal OpenDebit,
    decimal OpenCredit,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal CloseDebit,
    decimal CloseCredit);

/// <summary>
/// Parsira XLSX, CSV i XML fajlove bruto bilansa po šablonu kolona ili automatskom prepoznavanju zaglavlja.
/// </summary>
public interface ITrialBalanceFileParser
{
    IReadOnlyList<ParsedTrialBalanceRow> Parse(
        Stream fileStream,
        string fileName,
        TrialBalanceColumnMap? columnMap = null,
        string delimiter = ";",
        bool hasHeaderRow = true,
        string decimalSeparator = ",");
}

/// <summary>
/// Izvozi deterministički obračunate finansijske izvještaje u XLSX (sa Excel formulama) i brendirani PDF.
/// </summary>
public interface IStatementExporter
{
    byte[] ExportXlsx(FinancialStatementResult statement, string statusLabel);
    byte[] ExportPdf(FinancialStatementResult statement, string statusLabel);
}
