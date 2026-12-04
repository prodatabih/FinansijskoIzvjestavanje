using System.Globalization;
using ClosedXML.Excel;
using FinIzv.Application.Abstractions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FinIzv.Infrastructure.Exports;

/// <summary>
/// Izvoz objedinjenog Board Pack izvještaja za sjednicu upravnog odbora (PDF i XLSX):
/// Executive KPI semafori + Upravljački P&amp;L + Cost Waterfall + Obrtni kapital (CCC &amp; Aging) + Anomalije.
/// </summary>
public sealed class BoardPackExporter : IBoardPackExporter
{
    private static readonly CultureInfo BsCulture = CultureInfo.GetCultureInfo("bs-Latn-BA");

    static BoardPackExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] ExportBoardPackXlsx(BoardPackDataDto pack)
    {
        using var wb = new XLWorkbook();

        // 1. Executive Summary KPI
        var wsKpi = wb.Worksheets.Add("Executive KPI");
        wsKpi.Cell(1, 1).Value = $"BOARD PACK — {pack.ExecutiveKpis.TenantName} ({pack.ExecutiveKpis.PeriodLabel})";
        wsKpi.Cell(1, 1).Style.Font.Bold = true;
        wsKpi.Cell(1, 1).Style.Font.FontSize = 13;

        string[] kpiHeaders = ["Kategorija", "Pokazatelj", "Tekuća vrijednost", "Prethodna vrijednost", "Promjena %", "Status", "Formula"];
        for (var i = 0; i < kpiHeaders.Length; i++)
        {
            wsKpi.Cell(3, i + 1).Value = kpiHeaders[i];
            wsKpi.Cell(3, i + 1).Style.Font.Bold = true;
            wsKpi.Cell(3, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF1F0");
        }

        var row = 4;
        foreach (var c in pack.ExecutiveKpis.Cards)
        {
            wsKpi.Cell(row, 1).Value = c.Category;
            wsKpi.Cell(row, 2).Value = c.Label;
            if (c.CurrentValue.HasValue) wsKpi.Cell(row, 3).Value = c.CurrentValue.Value;
            else wsKpi.Cell(row, 3).Value = "n/a";
            if (c.PreviousValue.HasValue) wsKpi.Cell(row, 4).Value = c.PreviousValue.Value;
            else wsKpi.Cell(row, 4).Value = "—";
            if (c.ChangePct.HasValue) wsKpi.Cell(row, 5).Value = c.ChangePct.Value;
            wsKpi.Cell(row, 6).Value = StatusLabel(c.TrafficLight);
            wsKpi.Cell(row, 7).Value = c.Formula;
            row++;
        }
        wsKpi.Columns().AdjustToContents();

        // 2. Upravljački P&L
        var wsPnl = wb.Worksheets.Add("Upravljački P&L");
        wsPnl.Cell(1, 1).Value = $"Upravljački Bilans uspjeha — {pack.ManagementPnl.PeriodLabel} ({pack.ManagementPnl.Mode})";
        wsPnl.Cell(1, 1).Style.Font.Bold = true;

        string[] pnlHeaders = ["Oznaka", "Pozicija", $"Iznos ({pack.ManagementPnl.Currency})", "Uporedno", "Odstupanje", "Odstupanje %", "% prihoda"];
        for (var i = 0; i < pnlHeaders.Length; i++)
        {
            wsPnl.Cell(3, i + 1).Value = pnlHeaders[i];
            wsPnl.Cell(3, i + 1).Style.Font.Bold = true;
            wsPnl.Cell(3, i + 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#EAF1F0");
        }

        row = 4;
        foreach (var l in pack.ManagementPnl.Lines)
        {
            wsPnl.Cell(row, 1).Value = l.Code;
            wsPnl.Cell(row, 2).Value = l.Label;
            wsPnl.Cell(row, 3).Value = l.Amount;
            wsPnl.Cell(row, 3).Style.NumberFormat.Format = "#,##0.00";
            if (l.CompareAmount.HasValue)
            {
                wsPnl.Cell(row, 4).Value = l.CompareAmount.Value;
                wsPnl.Cell(row, 4).Style.NumberFormat.Format = "#,##0.00";
            }
            if (l.VarianceAmount.HasValue)
            {
                wsPnl.Cell(row, 5).Value = l.VarianceAmount.Value;
                wsPnl.Cell(row, 5).Style.NumberFormat.Format = "#,##0.00";
            }
            if (l.VariancePct.HasValue) wsPnl.Cell(row, 6).Value = l.VariancePct.Value;
            if (l.PercentOfRevenue.HasValue) wsPnl.Cell(row, 7).Value = l.PercentOfRevenue.Value;
            if (l.IsSubtotal)
            {
                wsPnl.Range(row, 1, row, 7).Style.Font.Bold = true;
                wsPnl.Range(row, 1, row, 7).Style.Fill.BackgroundColor = XLColor.FromHtml("#F4F6F6");
            }
            row++;
        }
        wsPnl.Columns().AdjustToContents();

        // 3. Obrtni kapital (CCC)
        var wsWc = wb.Worksheets.Add("Obrtni kapital CCC");
        wsWc.Cell(1, 1).Value = $"Obrtni kapital i Cash Conversion Cycle — {pack.WorkingCapital.PeriodLabel}";
        wsWc.Cell(1, 1).Style.Font.Bold = true;
        var wcRows = new (string Label, string Val)[]
        {
            ("Potraživanja od kupaca", FmtMoney(pack.WorkingCapital.Receivables, pack.WorkingCapital.Currency)),
            ("Zalihe", FmtMoney(pack.WorkingCapital.Inventory, pack.WorkingCapital.Currency)),
            ("Obaveze prema dobavljačima", FmtMoney(pack.WorkingCapital.Payables, pack.WorkingCapital.Currency)),
            ("Neto obrtni kapital (NWC)", FmtMoney(pack.WorkingCapital.NetWorkingCapital, pack.WorkingCapital.Currency)),
            ("Operativni obrtni kapital (OWC)", FmtMoney(pack.WorkingCapital.OperatingWorkingCapital, pack.WorkingCapital.Currency)),
            ("DSO (dani naplate)", pack.WorkingCapital.DsoDays?.ToString("N1", BsCulture) ?? "n/a"),
            ("DIO (dani zaliha)", pack.WorkingCapital.DioDays?.ToString("N1", BsCulture) ?? "n/a"),
            ("DPO (dani plaćanja)", pack.WorkingCapital.DpoDays?.ToString("N1", BsCulture) ?? "n/a"),
            ("CCC = DSO + DIO − DPO (dana)", pack.WorkingCapital.CccDays?.ToString("N1", BsCulture) ?? "n/a")
        };
        row = 3;
        foreach (var (lbl, val) in wcRows)
        {
            wsWc.Cell(row, 1).Value = lbl;
            wsWc.Cell(row, 2).Value = val;
            if (lbl.StartsWith("CCC")) wsWc.Range(row, 1, row, 2).Style.Font.Bold = true;
            row++;
        }
        wsWc.Columns().AdjustToContents();

        // 4. Anomalije
        var wsAn = wb.Worksheets.Add("Anomalije");
        string[] anHeaders = ["Ozbiljnost", "Kategorija", "Konto", "Naslov", "Objašnjenje", "Status pregleda", "Komentar"];
        for (var i = 0; i < anHeaders.Length; i++)
        {
            wsAn.Cell(1, i + 1).Value = anHeaders[i];
            wsAn.Cell(1, i + 1).Style.Font.Bold = true;
        }
        row = 2;
        foreach (var a in pack.Anomalies)
        {
            wsAn.Cell(row, 1).Value = a.Severity;
            wsAn.Cell(row, 2).Value = a.Category;
            wsAn.Cell(row, 3).Value = a.AccountCode ?? "—";
            wsAn.Cell(row, 4).Value = a.Title;
            wsAn.Cell(row, 5).Value = a.Explanation;
            wsAn.Cell(row, 6).Value = a.ReviewStatus;
            wsAn.Cell(row, 7).Value = a.ReviewComment ?? "";
            row++;
        }
        wsAn.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportBoardPackPdf(BoardPackDataDto pack)
    {
        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor("#1D292B"));

                page.Header().Column(col =>
                {
                    col.Item().Text("BOARD PACK — IZVRŠNI FINANSIJSKI PREGLED").FontSize(13).SemiBold().FontColor("#0F766E");
                    col.Item().Text($"{pack.ExecutiveKpis.TenantName} · Period: {pack.ExecutiveKpis.PeriodLabel} · Valuta: {pack.ExecutiveKpis.Currency}")
                        .FontSize(9).FontColor("#475569");
                    col.Item().PaddingTop(4).LineHorizontal(1).LineColor("#CBD5E1");
                });

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Spacing(12);

                    // 1. Executive KPI tabela
                    col.Item().Text("1. Executive KPI Dashboard (semafori)").FontSize(11).SemiBold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2);
                            c.RelativeColumn(3);
                            c.RelativeColumn(2);
                            c.RelativeColumn(1.5f);
                        });
                        t.Header(h =>
                        {
                            h.Cell().Background("#EAF1F0").Padding(4).Text("Kategorija").SemiBold();
                            h.Cell().Background("#EAF1F0").Padding(4).Text("Pokazatelj").SemiBold();
                            h.Cell().Background("#EAF1F0").Padding(4).AlignRight().Text("Vrijednost").SemiBold();
                            h.Cell().Background("#EAF1F0").Padding(4).AlignCenter().Text("Semafor").SemiBold();
                        });
                        foreach (var c in pack.ExecutiveKpis.Cards)
                        {
                            t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(c.Category);
                            t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(c.Label);
                            t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).AlignRight()
                                .Text(FmtKpiValue(c.CurrentValue, c.Unit, pack.ExecutiveKpis.Currency));
                            var color = c.TrafficLight switch
                            {
                                "good" => "#15803D",
                                "warn" => "#B45309",
                                "bad" => "#B91C1C",
                                _ => "#64748B"
                            };
                            t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).AlignCenter()
                                .Text(StatusLabel(c.TrafficLight)).SemiBold().FontColor(color);
                        }
                    });

                    // 2. Upravljački P&L
                    col.Item().Text($"2. Upravljački Bilans uspjeha ({pack.ManagementPnl.Mode})").FontSize(11).SemiBold();
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(4);
                            c.RelativeColumn(2);
                            c.RelativeColumn(1.5f);
                        });
                        t.Header(h =>
                        {
                            h.Cell().Background("#EAF1F0").Padding(4).Text("Pozicija").SemiBold();
                            h.Cell().Background("#EAF1F0").Padding(4).AlignRight().Text($"Iznos ({pack.ManagementPnl.Currency})").SemiBold();
                            h.Cell().Background("#EAF1F0").Padding(4).AlignRight().Text("% prihoda").SemiBold();
                        });
                        foreach (var l in pack.ManagementPnl.Lines)
                        {
                            var bg = l.IsSubtotal ? "#F4F6F6" : "#FFFFFF";
                            var txt1 = t.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(l.Label);
                            var txt2 = t.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).AlignRight()
                                .Text(l.Amount.ToString("N2", BsCulture));
                            var txt3 = t.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).AlignRight()
                                .Text(l.PercentOfRevenue.HasValue ? $"{l.PercentOfRevenue.Value:N1}%" : "n/a");
                            if (l.IsSubtotal) { txt1.SemiBold(); txt2.SemiBold(); txt3.SemiBold(); }
                        }
                    });

                    // 3. Obrtni kapital (CCC)
                    col.Item().Text("3. Obrtni kapital i Cash Conversion Cycle (CCC)").FontSize(11).SemiBold();
                    col.Item().Text(
                        $"DSO: {(pack.WorkingCapital.DsoDays?.ToString("N1", BsCulture) ?? "n/a")} dana  |  " +
                        $"DIO: {(pack.WorkingCapital.DioDays?.ToString("N1", BsCulture) ?? "n/a")} dana  |  " +
                        $"DPO: {(pack.WorkingCapital.DpoDays?.ToString("N1", BsCulture) ?? "n/a")} dana  |  " +
                        $"CCC: {(pack.WorkingCapital.CccDays?.ToString("N1", BsCulture) ?? "n/a")} dana  |  " +
                        $"NWC: {FmtMoney(pack.WorkingCapital.NetWorkingCapital, pack.WorkingCapital.Currency)}")
                        .SemiBold();

                    // 4. Top anomalije
                    if (pack.Anomalies.Count > 0)
                    {
                        col.Item().Text($"4. Detektovane anomalije ({pack.Anomalies.Count})").FontSize(11).SemiBold();
                        foreach (var a in pack.Anomalies.Take(10))
                        {
                            col.Item().Text($"• [{a.Severity.ToUpperInvariant()} / {a.ReviewStatus}] {a.Title} — {a.Explanation}").FontSize(8.5f);
                        }
                    }
                });

                page.Footer().AlignRight().Text(t =>
                {
                    t.Span($"Generisano {pack.GeneratedAt:dd.MM.yyyy HH:mm} UTC · FinIzv Board Pack · Stranica ").FontSize(8).FontColor("#64748B");
                    t.CurrentPageNumber().FontSize(8);
                });
            });
        });

        return doc.GeneratePdf();
    }

    private static string StatusLabel(string status) => status switch
    {
        "good" => "ZELENO",
        "warn" => "ŽUTO",
        "bad" => "CRVENO",
        _ => "—"
    };

    private static string FmtMoney(decimal v, string currency) => $"{v.ToString("N2", BsCulture)} {currency}";

    private static string FmtKpiValue(decimal? v, string unit, string currency)
    {
        if (!v.HasValue) return "n/a";
        return unit switch
        {
            "currency" => FmtMoney(v.Value, currency),
            "percent" => $"{v.Value.ToString("N1", BsCulture)}%",
            "days" => $"{v.Value.ToString("N1", BsCulture)} d",
            _ => v.Value.ToString("N2", BsCulture)
        };
    }
}
