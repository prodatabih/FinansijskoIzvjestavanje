using ClosedXML.Excel;
using FinIzv.Infrastructure.Ingestion;
using Xunit;

namespace FinIzv.UnitTests;

/// <summary>
/// Jedinični testovi za determinističko parsiranje stvarnih ERP Excel bruto bilansa
/// (naslovni redovi, dvoredno spojeno zaglavlje, vraćanje vodeće nule klase 0, uklanjanje međuzbirova i 'U K U P N O').
/// </summary>
public sealed class TrialBalanceParserUnitTests
{
    [Fact]
    public void ParseXlsx_MultiRowErpHeader_RestoresClassZeroLeadingZero_AndSkipsSubtotals()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Bruto bilans");

        // Naslovni redovi iznad tabele (R1-R7)
        ws.Cell("A1").Value = "Test Kompanija d.o.o.";
        ws.Cell("A2").Value = "Banja Luka";
        ws.Cell("A6").Value = "BRUTO BILANS";
        ws.Cell("A7").Value = "za period od 01.01.2026 do 31.12.2026";

        // Dvoredno spojeno zaglavlje (R11 + R12)
        ws.Cell("A11").Value = "KONTO I NAZIV";
        ws.Range("A11:D12").Merge();
        ws.Cell("E11").Value = "POČETNO STANJE";
        ws.Range("E11:H11").Merge();
        ws.Cell("I11").Value = "TEKUĆI PROMET";
        ws.Range("I11:L11").Merge();
        ws.Cell("M11").Value = "UKUPAN PROMET";
        ws.Range("M11:P11").Merge();

        string[] subHeaders = ["DUGUJE", "POTRAŽUJE", "DUG.SALDO", "POTR.SALDO"];
        for (var i = 0; i < 4; i++)
        {
            ws.Cell(12, 5 + i).Value = subHeaders[i];
            ws.Cell(12, 9 + i).Value = subHeaders[i];
            ws.Cell(12, 13 + i).Value = subHeaders[i];
        }

        // Klasa 0 sa skinutom vodećom nulom (Excel numerički format) + međuzbirovi
        void AddRow(int r, object code, string name, double oD, double oP, double pD, double pP, double cD, double cP)
        {
            ws.Cell(r, 1).Value = XLCellValue.FromObject(code);
            ws.Cell(r, 2).Value = name;
            ws.Range(r, 2, r, 4).Merge();
            ws.Cell(r, 5).Value = oD;
            ws.Cell(r, 6).Value = oP;
            ws.Cell(r, 9).Value = pD;
            ws.Cell(r, 10).Value = pP;
            ws.Cell(r, 15).Value = cD;
            ws.Cell(r, 16).Value = cP;
        }

        AddRow(13, 13001, "Softver", 10000, 0, 0, 0, 10000, 0);
        AddRow(14, 13, "NEMATERIJALNA IMOVINA", 10000, 0, 0, 0, 10000, 0);
        AddRow(15, 1, "GRUPA 01", 10000, 0, 0, 0, 10000, 0);
        AddRow(16, 0, "KLASA 0", 10000, 0, 0, 0, 10000, 0);

        // Klasa 2 i Klasa 3 + listni sintetički konto 432
        AddRow(17, 24100, "Žiro račun", 5000, 0, 2000, 500, 6500, 0);
        AddRow(18, 24, "GOTOVINA", 5000, 0, 2000, 500, 6500, 0);
        AddRow(19, 2, "KLASA 2", 5000, 0, 2000, 500, 6500, 0);
        AddRow(20, 30000, "Osnovni kapital", 0, 15000, 0, 0, 0, 15000);
        AddRow(21, 3, "KLASA 3", 0, 15000, 0, 0, 0, 15000);
        AddRow(22, 432, "Dobavljači u RS", 0, 0, 500, 2000, 0, 1500);
        AddRow(23, 43, "DOBAVLJAČI", 0, 0, 500, 2000, 0, 1500);
        AddRow(24, 4, "KLASA 4", 0, 0, 500, 2000, 0, 1500);
        AddRow(25, "U K U P N O", "", 15000, 15000, 2500, 2500, 16500, 16500);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;

        var parser = new TrialBalanceFileParser();
        var rows = parser.Parse(ms, "erp_export.xlsx");

        // Samo 4 listna konta: 013001, 24100, 30000, 432 (svi međuzbirovi i 'U K U P N O' uklonjeni)
        Assert.Equal(4, rows.Count);
        Assert.Contains(rows, r => r.AccountCode == "013001" && r.AccountName == "Softver" && r.OpenDebit == 10000m && r.CloseDebit == 10000m);
        Assert.Contains(rows, r => r.AccountCode == "24100" && r.PeriodDebit == 2000m && r.PeriodCredit == 500m && r.CloseDebit == 6500m);
        Assert.Contains(rows, r => r.AccountCode == "30000" && r.OpenCredit == 15000m && r.CloseCredit == 15000m);
        Assert.Contains(rows, r => r.AccountCode == "432" && r.CloseCredit == 1500m);

        // Potpuna ravnoteža bez višestrukog sabiranja
        Assert.Equal(15000m, rows.Sum(r => r.OpenDebit));
        Assert.Equal(15000m, rows.Sum(r => r.OpenCredit));
        Assert.Equal(2500m, rows.Sum(r => r.PeriodDebit));
        Assert.Equal(2500m, rows.Sum(r => r.PeriodCredit));
        Assert.Equal(16500m, rows.Sum(r => r.CloseDebit));
        Assert.Equal(16500m, rows.Sum(r => r.CloseCredit));
    }

    [Theory]
    [InlineData("013001", true)]
    [InlineData("20101", true)]
    [InlineData("4320", true)]
    [InlineData("6010", true)]
    [InlineData("7210", true)]
    [InlineData("8800", false)]
    [InlineData("8900", false)]
    [InlineData("980200", false)]
    [InlineData("986999", false)]
    public void IsStatutoryFinancialAccount_ExcludesOffBalanceClass8AndInternalClass9(string code, bool expected)
    {
        Assert.Equal(expected, FinIzv.Application.Engine.AccountPatternMatcher.IsStatutoryFinancialAccount(code));
    }
}
