using System.Globalization;
using ClosedXML.Excel;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FinIzv.Infrastructure.Exports;

/// <summary>
/// Izvoz determinističkih finansijskih izvještaja u XLSX (sa pravim Excel formulama) i brendirani PDF (svijetla štampa).
/// </summary>
public sealed class StatementExporter : IStatementExporter
{
    private static readonly CultureInfo BosnianCulture = CultureInfo.GetCultureInfo("bs-Latn-BA");

    static StatementExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] ExportXlsx(FinancialStatementResult statement, string statusLabel)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(statement.StatementType == StatementType.BalanceSheet ? "Bilans stanja" : "Bilans uspjeha");

        // Zaglavlje dokumenta
        ws.Cell(1, 1).Value = statement.SchemaName;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;

        ws.Cell(2, 1).Value = $"Firma: {statement.TenantName} (JIB: {statement.TenantJib})";
        ws.Cell(3, 1).Value = $"Period: {statement.PeriodLabel}" +
                              (statement.ComparePeriodLabel is not null ? $" | Uporedni period: {statement.ComparePeriodLabel}" : "") +
                              $" | Status: {statusLabel} | Valuta: {statement.Currency}";

        var headerRow = 5;
        ws.Cell(headerRow, 1).Value = "AOP";
        ws.Cell(headerRow, 2).Value = "Pozicija";
        ws.Cell(headerRow, 3).Value = $"Tekući period ({statement.PeriodLabel})";
        ws.Cell(headerRow, 4).Value = statement.ComparePeriodLabel is not null
            ? $"Uporedni period ({statement.ComparePeriodLabel})"
            : "Uporedni period";
        ws.Cell(headerRow, 5).Value = "Promjena";
        ws.Cell(headerRow, 6).Value = "Promjena (%)";

        var headerRange = ws.Range(headerRow, 1, headerRow, 6);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#e2edef");
        headerRange.Style.Border.BottomBorder = XLBorderStyleValues.Medium;

        // Mapa AOP koda na broj reda u Excelu radi ugradnje pravih Excel formula
        var rowByAop = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < statement.Lines.Count; i++)
        {
            rowByAop[statement.Lines[i].AopCode] = headerRow + 1 + i;
        }

        var rowIdx = headerRow + 1;
        foreach (var line in statement.Lines)
        {
            ws.Cell(rowIdx, 1).Value = line.AopCode;
            ws.Cell(rowIdx, 2).Value = new string(' ', line.IndentLevel * 3) + line.Label;

            var excelFormulaC = TryBuildExcelFormula(line.FormulaExpression, "C", rowByAop);
            if (excelFormulaC is not null)
                ws.Cell(rowIdx, 3).FormulaA1 = excelFormulaC;
            else
                ws.Cell(rowIdx, 3).Value = line.CurrentAmount;

            if (line.CompareAmount.HasValue)
            {
                var excelFormulaD = TryBuildExcelFormula(line.FormulaExpression, "D", rowByAop);
                if (excelFormulaD is not null)
                    ws.Cell(rowIdx, 4).FormulaA1 = excelFormulaD;
                else
                    ws.Cell(rowIdx, 4).Value = line.CompareAmount.Value;

                ws.Cell(rowIdx, 5).FormulaA1 = $"=C{rowIdx}-D{rowIdx}";
                ws.Cell(rowIdx, 6).FormulaA1 = $"=IF(D{rowIdx}=0,\"n/a\",(C{rowIdx}-D{rowIdx})/ABS(D{rowIdx}))";
                ws.Cell(rowIdx, 6).Style.NumberFormat.Format = "0%";
            }
            else
            {
                ws.Cell(rowIdx, 4).Value = "—";
                ws.Cell(rowIdx, 5).Value = "—";
                ws.Cell(rowIdx, 6).Value = "—";
            }

            ws.Cell(rowIdx, 3).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(rowIdx, 4).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(rowIdx, 5).Style.NumberFormat.Format = "#,##0.00";

            if (line.LineType is SchemaLineType.Subtotal or SchemaLineType.Total)
            {
                var rRange = ws.Range(rowIdx, 1, rowIdx, 6);
                rRange.Style.Font.Bold = true;
                rRange.Style.Fill.BackgroundColor = line.LineType == SchemaLineType.Total
                    ? XLColor.FromHtml("#edf2f2")
                    : XLColor.FromHtml("#f4f7f7");
            }

            rowIdx++;
        }

        ws.Columns().AdjustToContents();
        ws.Column(2).Width = Math.Max(ws.Column(2).Width, 48);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportPdf(FinancialStatementResult statement, string statusLabel)
    {
        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(1.5f, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor("#131d1f"));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(statement.SchemaName).Bold().FontSize(13).FontColor("#0d5a66");
                            c.Item().Text($"{statement.TenantName} · JIB: {statement.TenantJib}").FontSize(9).FontColor("#4c5f62");
                        });
                        row.ConstantItem(110).AlignRight().Border(1).BorderColor("#d8e1e2").Background("#f4f7f7").Padding(4)
                            .AlignCenter().Text(statusLabel).Bold().FontSize(8).FontColor("#0a464f");
                    });
                    col.Item().PaddingTop(4).Text(
                        $"Period: {statement.PeriodLabel}" +
                        (statement.ComparePeriodLabel is not null ? $"   |   Uporedni: {statement.ComparePeriodLabel}" : "") +
                        $"   |   Valuta: {statement.Currency}   |   Generisano: {statement.ComputedAt:dd.MM.yyyy. HH:mm}")
                        .FontSize(8).FontColor("#4c5f62");
                    col.Item().PaddingVertical(6).LineHorizontal(1).LineColor("#b9c7c9");
                });

                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(36); // AOP
                        cols.RelativeColumn(4);  // Pozicija
                        cols.RelativeColumn(1.5f); // Tekući
                        cols.RelativeColumn(1.5f); // Uporedni
                        cols.RelativeColumn(1.3f); // Promjena
                    });

                    table.Header(header =>
                    {
                        IContainer HeaderCell(IContainer c) =>
                            c.Background("#edf2f2").BorderBottom(1).BorderColor("#b9c7c9").Padding(4);

                        header.Cell().Element(HeaderCell).Text("AOP").Bold().FontSize(8);
                        header.Cell().Element(HeaderCell).Text("Pozicija").Bold().FontSize(8);
                        header.Cell().Element(HeaderCell).AlignRight().Text("Tekući").Bold().FontSize(8);
                        header.Cell().Element(HeaderCell).AlignRight().Text("Uporedni").Bold().FontSize(8);
                        header.Cell().Element(HeaderCell).AlignRight().Text("Promjena").Bold().FontSize(8);
                    });

                    foreach (var line in statement.Lines)
                    {
                        var isHighlight = line.LineType is SchemaLineType.Subtotal or SchemaLineType.Total;
                        var bg = line.LineType == SchemaLineType.Total ? "#e2edef"
                            : line.LineType == SchemaLineType.Subtotal ? "#f4f7f7"
                            : "#ffffff";

                        IContainer DataCell(IContainer c) =>
                            c.Background(bg).BorderBottom(0.5f).BorderColor("#d8e1e2").PaddingVertical(3).PaddingHorizontal(4);

                        var labelText = new string(' ', line.IndentLevel * 3) + line.Label;

                        table.Cell().Element(DataCell).Text(t =>
                        {
                            var span = t.Span(line.AopCode).FontSize(8);
                            if (isHighlight) span.Bold();
                        });

                        table.Cell().Element(DataCell).Text(t =>
                        {
                            var span = t.Span(labelText).FontSize(8.5f);
                            if (isHighlight) span.Bold();
                        });

                        table.Cell().Element(DataCell).AlignRight().Text(t =>
                        {
                            var span = t.Span(FormatBosnian(line.CurrentAmount)).FontSize(8.5f);
                            if (isHighlight) span.Bold();
                        });

                        table.Cell().Element(DataCell).AlignRight().Text(t =>
                        {
                            var txt = line.CompareAmount.HasValue ? FormatBosnian(line.CompareAmount.Value) : "—";
                            var span = t.Span(txt).FontSize(8.5f);
                            if (isHighlight) span.Bold();
                        });

                        table.Cell().Element(DataCell).AlignRight().Text(t =>
                        {
                            var txt = line.ChangeAmount.HasValue ? FormatBosnian(line.ChangeAmount.Value) : "—";
                            var span = t.Span(txt).FontSize(8.5f);
                            if (isHighlight) span.Bold();
                        });
                    }
                });

                page.Footer().Column(col =>
                {
                    col.Item().PaddingTop(8).LineHorizontal(0.5f).LineColor("#d8e1e2");
                    col.Item().PaddingTop(4).Row(row =>
                    {
                        var balanceNote = statement.StatementType == StatementType.BalanceSheet
                            ? (statement.IsStatementBalanced
                                ? "[OK] Ravnoteža potvrđena: Aktiva = Pasiva"
                                : $"[UPOZORENJE] Razlika Aktiva - Pasiva = {FormatBosnian(statement.BalanceDifference ?? 0m)}")
                            : "Deterministički obračun — FinIzv";

                        row.RelativeItem().Text(balanceNote).FontSize(8).FontColor(statement.IsStatementBalanced ? "#256b4b" : "#9e3227");
                        row.ConstantItem(80).AlignRight().Text(t =>
                        {
                            t.Span("Strana ").FontSize(8).FontColor("#7c8c8e");
                            t.CurrentPageNumber().FontSize(8).FontColor("#7c8c8e");
                            t.Span(" / ").FontSize(8).FontColor("#7c8c8e");
                            t.TotalPages().FontSize(8).FontColor("#7c8c8e");
                        });
                    });
                });
            });
        });

        return doc.GeneratePdf();
    }

    private static string FormatBosnian(decimal value) => value.ToString("#,##0.00", BosnianCulture);

    /// <summary>
    /// Pretvara jednostavne determinističke AOP formule (SUM(002..007), 001+008, 201-204) u Excel formule.
    /// Za specijalne funkcije (MAX0/MIN0/@NET_PROFIT) vraća null pa se upisuje tačan izračunati broj.
    /// </summary>
    private static string? TryBuildExcelFormula(string? formula, string colLetter, Dictionary<string, int> rowByAop)
    {
        if (string.IsNullOrWhiteSpace(formula) ||
            formula.Contains('@') ||
            formula.Contains("MAX0", StringComparison.OrdinalIgnoreCase) ||
            formula.Contains("MIN0", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var expr = formula.Trim();

        // SUM(002..007) -> SUM(C7:C12)
        if (expr.StartsWith("SUM(", StringComparison.OrdinalIgnoreCase) && expr.EndsWith(')') && expr.Contains(".."))
        {
            var inner = expr[4..^1];
            var parts = inner.Split("..", StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && rowByAop.TryGetValue(parts[0], out var r1) && rowByAop.TryGetValue(parts[1], out var r2))
                return $"=SUM({colLetter}{r1}:{colLetter}{r2})";
            return null;
        }

        // Prosti izrazi sa + i - nad AOP kodovima (npr. 001+008, 211+212-213+214-215)
        var tokens = expr.Split(['+', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0 || tokens.Any(t => !rowByAop.ContainsKey(t)))
            return null;

        var rebuilt = "=";
        var idx = 0;
        foreach (var tok in tokens)
        {
            var pos = expr.IndexOf(tok, idx, StringComparison.Ordinal);
            if (pos > idx)
                rebuilt += expr[idx..pos].Trim();
            rebuilt += $"{colLetter}{rowByAop[tok]}";
            idx = pos + tok.Length;
        }
        return rebuilt;
    }
}
