using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ClosedXML.Excel;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;

namespace FinIzv.Infrastructure.Ingestion;

/// <summary>
/// Deterministički parser za XLSX, CSV i XML bruto bilanse sa podrškom za šablone kolona i BH/EU decimale.
/// </summary>
public sealed class TrialBalanceFileParser : ITrialBalanceFileParser
{
    public IReadOnlyList<ParsedTrialBalanceRow> Parse(
        Stream fileStream,
        string fileName,
        TrialBalanceColumnMap? columnMap = null,
        string delimiter = ";",
        bool hasHeaderRow = true,
        string decimalSeparator = ",")
    {
        var map = columnMap ?? new TrialBalanceColumnMap();
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

        return ext switch
        {
            ".xlsx" => ParseXlsx(fileStream, map, hasHeaderRow, decimalSeparator),
            ".csv" or ".txt" or ".tsv" => ParseCsv(fileStream, map, delimiter, hasHeaderRow, decimalSeparator),
            ".xml" => ParseXml(fileStream, decimalSeparator),
            _ => throw DomainException.Validation("UNSUPPORTED_FILE_FORMAT",
                "Podržani formati bruto bilansa su XLSX, CSV i XML.")
        };
    }

    private static IReadOnlyList<ParsedTrialBalanceRow> ParseXlsx(
        Stream stream,
        TrialBalanceColumnMap map,
        bool hasHeaderRow,
        string decimalSeparator)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.FirstOrDefault()
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl ne sadrži nijedan radni list.");

        var range = ws.RangeUsed();
        if (range is null)
            return [];

        var allRows = range.Rows().ToList();
        if (allRows.Count == 0)
            return [];

        var colIndices = hasHeaderRow
            ? ResolveHeaderIndices(allRows[0].Cells().Select(c => c.GetString()).ToList(), map)
            : DefaultIndices();

        var startIdx = hasHeaderRow ? 1 : 0;
        var result = new List<ParsedTrialBalanceRow>();

        for (var r = startIdx; r < allRows.Count; r++)
        {
            var cells = allRows[r].Cells().ToList();
            string GetStr(int idx) => idx >= 0 && idx < cells.Count ? cells[idx].GetFormattedString().Trim() : string.Empty;
            decimal GetDec(int idx)
            {
                if (idx < 0 || idx >= cells.Count) return 0m;
                var cell = cells[idx];
                if (cell.DataType == XLDataType.Number)
                    return Math.Round((decimal)cell.GetDouble(), 2);
                return ParseDecimal(cell.GetFormattedString(), decimalSeparator);
            }

            var row = BuildRow(GetStr, GetDec, colIndices);
            if (row is not null)
                result.Add(row);
        }

        return result;
    }

    private static IReadOnlyList<ParsedTrialBalanceRow> ParseCsv(
        Stream stream,
        TrialBalanceColumnMap map,
        string delimiter,
        bool hasHeaderRow,
        string decimalSeparator)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                lines.Add(line);
        }

        if (lines.Count == 0)
            return [];

        // Automatsko prepoznavanje separatora ako zadani ne dijeli zaglavlje
        var sepChar = string.IsNullOrEmpty(delimiter) ? ';' : delimiter[0];
        if (!lines[0].Contains(sepChar))
        {
            if (lines[0].Contains(';')) sepChar = ';';
            else if (lines[0].Contains('\t')) sepChar = '\t';
            else if (lines[0].Contains(',')) sepChar = ',';
        }

        var firstCols = SplitCsvLine(lines[0], sepChar);
        var colIndices = hasHeaderRow ? ResolveHeaderIndices(firstCols, map) : DefaultIndices();
        var startIdx = hasHeaderRow ? 1 : 0;

        var result = new List<ParsedTrialBalanceRow>();
        for (var i = startIdx; i < lines.Count; i++)
        {
            var cols = SplitCsvLine(lines[i], sepChar);
            string GetStr(int idx) => idx >= 0 && idx < cols.Count ? cols[idx].Trim() : string.Empty;
            decimal GetDec(int idx) => idx >= 0 && idx < cols.Count ? ParseDecimal(cols[idx], decimalSeparator) : 0m;

            var row = BuildRow(GetStr, GetDec, colIndices);
            if (row is not null)
                result.Add(row);
        }

        return result;
    }

    private static IReadOnlyList<ParsedTrialBalanceRow> ParseXml(Stream stream, string decimalSeparator)
    {
        var doc = XDocument.Load(stream);
        var root = doc.Root ?? throw DomainException.Validation("INVALID_XML", "XML dokument je prazan.");

        var rowElements = root.Descendants()
            .Where(e => e.Name.LocalName.ToLowerInvariant() is "row" or "stavka" or "line" or "konto")
            .Where(e => e.HasElements)
            .ToList();

        var result = new List<ParsedTrialBalanceRow>();
        foreach (var el in rowElements)
        {
            string GetField(params string[] names)
            {
                foreach (var n in names)
                {
                    var child = el.Elements().FirstOrDefault(c => string.Equals(c.Name.LocalName, n, StringComparison.OrdinalIgnoreCase));
                    if (child is not null) return child.Value.Trim();
                }
                return string.Empty;
            }

            var code = GetField("Konto", "AccountCode", "Sifra", "Code");
            if (string.IsNullOrWhiteSpace(code)) continue;

            var name = GetField("Naziv", "NazivKonta", "AccountName", "Name");
            var openD = ParseDecimal(GetField("PocetnoD", "OpenDebit", "PocetnoStanjeD"), decimalSeparator);
            var openP = ParseDecimal(GetField("PocetnoP", "OpenCredit", "PocetnoStanjeP"), decimalSeparator);
            var perD = ParseDecimal(GetField("PrometD", "PeriodDebit", "PrometPeriodaD"), decimalSeparator);
            var perP = ParseDecimal(GetField("PrometP", "PeriodCredit", "PrometPeriodaP"), decimalSeparator);
            var closeD = ParseDecimal(GetField("SaldoD", "ZakljucniSaldoD", "CloseDebit"), decimalSeparator);
            var closeP = ParseDecimal(GetField("SaldoP", "ZakljucniSaldoP", "CloseCredit"), decimalSeparator);

            if (closeD == 0m && closeP == 0m && (openD != 0m || openP != 0m || perD != 0m || perP != 0m))
            {
                var net = (openD + perD) - (openP + perP);
                closeD = net > 0 ? net : 0m;
                closeP = net < 0 ? -net : 0m;
            }

            result.Add(new ParsedTrialBalanceRow(code, name, openD, openP, perD, perP, closeD, closeP));
        }

        return result;
    }

    private sealed record ColumnIndices(int Code, int Name, int OpenD, int OpenP, int PeriodD, int PeriodP, int CloseD, int CloseP);

    private static ColumnIndices DefaultIndices() => new(0, 1, 2, 3, 4, 5, 6, 7);

    private static ColumnIndices ResolveHeaderIndices(List<string> headers, TrialBalanceColumnMap map)
    {
        int Find(string? configured, params string[] aliases)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(configured)) candidates.Add(Normalize(configured));
            candidates.AddRange(aliases.Select(Normalize));

            for (var i = 0; i < headers.Count; i++)
            {
                var h = Normalize(headers[i]);
                if (candidates.Contains(h)) return i;
            }
            for (var i = 0; i < headers.Count; i++)
            {
                var h = Normalize(headers[i]);
                if (candidates.Any(c => c.Length >= 4 && h.Contains(c))) return i;
            }
            return -1;
        }

        var codeIdx = Find(map.AccountCode, "konto", "sifra konta", "accountcode", "account_code", "account");
        var nameIdx = Find(map.AccountName, "naziv konta", "naziv", "opis", "accountname", "account_name");
        var openD = Find(map.OpenDebit, "pocetno stanje d", "pocetno d", "ps d", "open_d", "opendebit");
        var openP = Find(map.OpenCredit, "pocetno stanje p", "pocetno p", "ps p", "open_p", "opencredit");
        var perD = Find(map.PeriodDebit, "promet perioda d", "promet d", "duguje", "period_d", "perioddebit");
        var perP = Find(map.PeriodCredit, "promet perioda p", "promet p", "potrazuje", "period_p", "periodcredit");
        var closeD = Find(map.CloseDebit, "zakljucni saldo d", "saldo d", "krajnji saldo d", "close_d", "closedebit");
        var closeP = Find(map.CloseCredit, "zakljucni saldo p", "saldo p", "krajnji saldo p", "close_p", "closecredit");

        if (codeIdx < 0)
            throw DomainException.Validation("MISSING_ACCOUNT_COLUMN",
                $"Nije pronađena kolona za šifru konta ('{map.AccountCode}'). Provjerite zaglavlje ili izaberite odgovarajući ERP šablon.");

        return new ColumnIndices(codeIdx, nameIdx, openD, openP, perD, perP, closeD, closeP);
    }

    private static ParsedTrialBalanceRow? BuildRow(Func<int, string> getStr, Func<int, decimal> getDec, ColumnIndices idx)
    {
        var code = getStr(idx.Code);
        if (string.IsNullOrWhiteSpace(code))
            return null;

        // Preskoči eventualne zbirne redove na dnu tabele (UKUPNO / TOTAL)
        var upper = code.ToUpperInvariant();
        if (upper.StartsWith("UKUPNO") || upper.StartsWith("TOTAL") || upper.StartsWith("ZBIR"))
            return null;

        var name = idx.Name >= 0 ? getStr(idx.Name) : string.Empty;
        var openD = getDec(idx.OpenD);
        var openP = getDec(idx.OpenP);
        var perD = getDec(idx.PeriodD);
        var perP = getDec(idx.PeriodP);
        var closeD = getDec(idx.CloseD);
        var closeP = getDec(idx.CloseP);

        // Ako zaključni saldo nije naveden u fajlu, izračunaj deterministički iz početnog i prometa
        if (idx.CloseD < 0 && idx.CloseP < 0)
        {
            var net = (openD + perD) - (openP + perP);
            closeD = net > 0m ? Math.Round(net, 2) : 0m;
            closeP = net < 0m ? Math.Round(-net, 2) : 0m;
        }

        return new ParsedTrialBalanceRow(code, name, openD, openP, perD, perP, closeD, closeP);
    }

    private static List<string> SplitCsvLine(string line, char sep)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == sep && !inQuotes)
            {
                cols.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        cols.Add(sb.ToString());
        return cols;
    }

    public static decimal ParseDecimal(string raw, string preferredDecimalSeparator = ",")
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0m;
        var s = raw.Trim().Replace(" ", "").Replace("\u00A0", "").Replace("KM", "", StringComparison.OrdinalIgnoreCase).Replace("BAM", "", StringComparison.OrdinalIgnoreCase);

        if (s.Contains(',') && s.Contains('.'))
        {
            // Odredi koji je decimalni separator po zadnjoj poziciji
            if (s.LastIndexOf(',') > s.LastIndexOf('.'))
                s = s.Replace(".", "").Replace(',', '.');
            else
                s = s.Replace(",", "");
        }
        else if (s.Contains(','))
        {
            s = s.Replace(',', '.');
        }
        else if (s.Contains('.') && preferredDecimalSeparator == "," && s.Count(c => c == '.') > 1)
        {
            s = s.Replace(".", "");
        }

        return decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var val)
            ? Math.Round(val, 2)
            : 0m;
    }

    private static string Normalize(string input) =>
        input.Trim().ToLowerInvariant()
            .Replace("č", "c").Replace("ć", "c").Replace("š", "s").Replace("ž", "z").Replace("đ", "d");
}
