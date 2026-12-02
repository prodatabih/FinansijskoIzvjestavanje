using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Services;
using FinIzv.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FinIzv.Infrastructure.Exports;

/// <summary>
/// Izvoz strukturiranog XML/JSON formata za agencije (FIA / APIF) i brendiranog VIP mjesečnog pregleda (PDF/XLSX).
/// </summary>
public sealed class Phase2Exporter : IPhase2Exporter
{
    private static readonly CultureInfo BosnianCulture = CultureInfo.GetCultureInfo("bs-Latn-BA");

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static Phase2Exporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] ExportAgencyXml(FinancialStatementResult statement, string statusLabel)
    {
        var agency = statement.Jurisdiction == Jurisdiction.RS ? "APIF" : "FIA";
        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement("FinansijskiIzvjestaj",
                new XAttribute("agencija", agency),
                new XAttribute("entitet", statement.Jurisdiction.ToString()),
                new XAttribute("sema", statement.SchemaCode),
                new XAttribute("status", statusLabel),
                new XElement("Zaglavlje",
                    new XElement("NazivDrustva", statement.TenantName),
                    new XElement("JIB", statement.TenantJib),
                    new XElement("Period", statement.PeriodLabel),
                    new XElement("UporedniPeriod", statement.ComparePeriodLabel ?? string.Empty),
                    new XElement("Valuta", statement.Currency),
                    new XElement("DatumGenerisanja", statement.ComputedAt.ToString("O")),
                    new XElement("RavnotezaPotvrdjena", statement.IsStatementBalanced)),
                new XElement("Pozicije",
                    statement.Lines.Select(l =>
                        new XElement("Pozicija",
                            new XAttribute("aop", l.AopCode),
                            new XAttribute("sekcija", l.Section),
                            new XAttribute("tip", l.LineType.ToString()),
                            new XElement("Naziv", l.Label),
                            new XElement("TekuciPeriod", l.CurrentAmount.ToString("0.00", CultureInfo.InvariantCulture)),
                            new XElement("UporedniPeriod", l.CompareAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty))))));

        using var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    public byte[] ExportAgencyJson(FinancialStatementResult statement, string statusLabel)
    {
        var agency = statement.Jurisdiction == Jurisdiction.RS ? "APIF" : "FIA";
        var payload = new
        {
            agencija = agency,
            entitet = statement.Jurisdiction.ToString(),
            sema = statement.SchemaCode,
            nazivSeme = statement.SchemaName,
            status = statusLabel,
            drustvo = new { naziv = statement.TenantName, jib = statement.TenantJib, valuta = statement.Currency },
            period = statement.PeriodLabel,
            uporedniPeriod = statement.ComparePeriodLabel,
            ravnoteza = new
            {
                uravnotezeno = statement.IsStatementBalanced,
                ukupnaAktiva = statement.TotalAssets,
                ukupnaPasiva = statement.TotalLiabilitiesAndEquity
            },
            pozicije = statement.Lines.Select(l => new
            {
                aop = l.AopCode,
                naziv = l.Label,
                sekcija = l.Section,
                tip = l.LineType.ToString(),
                tekuciPeriod = l.CurrentAmount,
                uporedniPeriod = l.CompareAmount
            })
        };

        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts));
    }

    public byte[] ExportMonthlyDashboardXlsx(MonthlyOverviewDto dashboard)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("VIP Pregled");

        ws.Cell(1, 1).Value = $"Mjesečni menadžerski pregled — {dashboard.TenantName}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(2, 1).Value = $"JIB: {dashboard.TenantJib} | Period: {dashboard.PeriodLabel} | Valuta: {dashboard.Currency}";

        ws.Cell(4, 1).Value = "Pokazatelj (KPI)";
        ws.Cell(4, 2).Value = "Tekući period";
        ws.Cell(4, 3).Value = "Prethodni period";
        ws.Cell(4, 4).Value = "Promjena (%)";
        ws.Range(4, 1, 4, 4).Style.Font.Bold = true;
        ws.Range(4, 1, 4, 4).Style.Fill.BackgroundColor = XLColor.FromHtml("#e2edef");

        var r = 5;
        foreach (var card in dashboard.Kpis.Cards)
        {
            ws.Cell(r, 1).Value = card.Label;
            ws.Cell(r, 2).Value = card.CurrentValue.HasValue ? card.CurrentValue.Value : "n/a";
            ws.Cell(r, 3).Value = card.PreviousValue.HasValue ? card.PreviousValue.Value : "—";
            ws.Cell(r, 4).Value = card.ChangePct.HasValue ? card.ChangePct.Value / 100m : "n/a";
            if (card.CurrentValue.HasValue) ws.Cell(r, 2).Style.NumberFormat.Format = "#,##0.00";
            if (card.PreviousValue.HasValue) ws.Cell(r, 3).Style.NumberFormat.Format = "#,##0.00";
            if (card.ChangePct.HasValue) ws.Cell(r, 4).Style.NumberFormat.Format = "0%";
            r++;
        }

        r += 1;
        ws.Cell(r, 1).Value = "Izvršni sažetak";
        ws.Cell(r, 1).Style.Font.Bold = true;
        r++;
        foreach (var bullet in dashboard.ExecutiveSummaryBullets)
        {
            ws.Cell(r, 1).Value = $"• {bullet}";
            r++;
        }

        ws.Columns().AdjustToContents();
        ws.Column(1).Width = Math.Max(ws.Column(1).Width, 44);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportMonthlyDashboardPdf(MonthlyOverviewDto dashboard)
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
                    col.Item().Text($"Mjesečni menadžerski pregled — {dashboard.TenantName}").Bold().FontSize(13).FontColor("#0d5a66");
                    col.Item().Text($"JIB: {dashboard.TenantJib} | Period: {dashboard.PeriodLabel}" +
                                    (dashboard.ComparePeriodLabel is not null ? $" | Uporedni: {dashboard.ComparePeriodLabel}" : "") +
                                    $" | Valuta: {dashboard.Currency}").FontSize(8.5f).FontColor("#4c5f62");
                    col.Item().PaddingVertical(6).LineHorizontal(1).LineColor("#b9c7c9");
                });

                page.Content().Column(col =>
                {
                    col.Spacing(10);

                    // Izvršni sažetak
                    col.Item().Background("#f4f7f7").Border(1).BorderColor("#d8e1e2").Padding(8).Column(c =>
                    {
                        c.Item().Text("Izvršni sažetak za menadžment").Bold().FontSize(10).FontColor("#0a464f");
                        foreach (var b in dashboard.ExecutiveSummaryBullets)
                            c.Item().PaddingTop(3).Text($"- {b}").FontSize(8.5f);
                    });

                    // KPI tabela
                    col.Item().Text("Ključni finansijski pokazatelji (KPI)").Bold().FontSize(10);
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(3);
                            cols.RelativeColumn(1.5f);
                            cols.RelativeColumn(1.5f);
                            cols.RelativeColumn(1.2f);
                        });
                        table.Header(h =>
                        {
                            IContainer H(IContainer x) => x.Background("#edf2f2").BorderBottom(1).BorderColor("#b9c7c9").Padding(4);
                            h.Cell().Element(H).Text("Pokazatelj").Bold().FontSize(8);
                            h.Cell().Element(H).AlignRight().Text("Tekući").Bold().FontSize(8);
                            h.Cell().Element(H).AlignRight().Text("Uporedni").Bold().FontSize(8);
                            h.Cell().Element(H).AlignRight().Text("Promjena").Bold().FontSize(8);
                        });
                        foreach (var k in dashboard.Kpis.Cards)
                        {
                            IContainer C(IContainer x) => x.BorderBottom(0.5f).BorderColor("#d8e1e2").Padding(3.5f);
                            table.Cell().Element(C).Text(k.Label).FontSize(8.5f);
                            table.Cell().Element(C).AlignRight().Text(FormatKpiValue(k.CurrentValue, k.Unit, dashboard.Currency)).FontSize(8.5f);
                            table.Cell().Element(C).AlignRight().Text(k.PreviousValue.HasValue ? FormatKpiValue(k.PreviousValue, k.Unit, dashboard.Currency) : "—").FontSize(8.5f);
                            table.Cell().Element(C).AlignRight().Text(k.ChangePct.HasValue ? $"{k.ChangePct.Value:+0;-0;0} %" : "n/a").FontSize(8.5f);
                        }
                    });

                    if (dashboard.Anomalies.Count > 0)
                    {
                        col.Item().Text("Detektovane anomalije i rizici").Bold().FontSize(10);
                        foreach (var a in dashboard.Anomalies.Take(6))
                        {
                            col.Item().Border(0.5f).BorderColor("#d8e1e2").Padding(5)
                                .Text($"[{a.Severity.ToUpperInvariant()}] {a.Title}: {a.Explanation}").FontSize(8);
                        }
                    }
                });

                page.Footer().AlignRight().Text($"FinIzv VIP Izvještaj · {dashboard.GeneratedAt:dd.MM.yyyy. HH:mm}").FontSize(7.5f).FontColor("#7c8c8e");
            });
        });

        return doc.GeneratePdf();
    }

    private static string FormatKpiValue(decimal? val, string unit, string currency)
    {
        if (!val.HasValue) return "n/a";
        return unit switch
        {
            "currency" => $"{val.Value.ToString("#,##0.00", BosnianCulture)} {currency}",
            "percent" => $"{Math.Round(val.Value)} %",
            "days" => $"{val.Value:0.0} dana",
            _ => val.Value.ToString("0.00", BosnianCulture)
        };
    }
}
