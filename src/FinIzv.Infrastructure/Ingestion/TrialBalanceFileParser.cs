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

        var firstRow = range.FirstRow().RowNumber();
        var lastRow = range.LastRow().RowNumber();
        var firstCol = range.FirstColumn().ColumnNumber();
        var lastCol = range.LastColumn().ColumnNumber();
        var colCount = lastCol - firstCol + 1;

        string ReadCellText(int rowNum, int zeroBasedCol) =>
            zeroBasedCol >= 0 && zeroBasedCol < colCount
                ? ws.Cell(rowNum, firstCol + zeroBasedCol).GetFormattedString().Trim()
                : string.Empty;

        decimal ReadCellDecimal(int rowNum, int zeroBasedCol)
        {
            if (zeroBasedCol < 0 || zeroBasedCol >= colCount) return 0m;
            var cell = ws.Cell(rowNum, firstCol + zeroBasedCol);
            if (cell.DataType == XLDataType.Number)
                return Math.Round((decimal)cell.GetDouble(), 2);
            return ParseDecimal(cell.GetFormattedString(), decimalSeparator);
        }

        ColumnIndices colIndices;
        int dataStartRow;

        if (!hasHeaderRow)
        {
            colIndices = DefaultIndices();
            dataStartRow = firstRow;
        }
        else
        {
            // Skeniraj prvih 30 redova (ERP izvozi često imaju naslov firme, grad i period iznad tabele)
            var scanLimit = Math.Min(lastRow, firstRow + 30);
            int? detectedHeaderRow = null;
            List<string>? combinedHeaders = null;
            var isTwoRowHeader = false;

            for (var r = firstRow; r <= scanLimit; r++)
            {
                var rowTexts = Enumerable.Range(0, colCount).Select(c => ReadCellText(r, c)).ToList();
                var hasKontoHeader = rowTexts.Any(t =>
                {
                    var n = Normalize(t);
                    return n == "konto" || n.StartsWith("konto ") || n.Contains("sifra konta") ||
                           n is "accountcode" or "account_code" or "account" ||
                           (!string.IsNullOrWhiteSpace(map.AccountCode) && n == Normalize(map.AccountCode));
                });

                if (!hasKontoHeader)
                    continue;

                detectedHeaderRow = r;

                // Provjeri da li sljedeći red sadrži podzaglavlja (npr. DUGUJE / POTRAŽUJE / DUG.SALDO / POTR.SALDO)
                if (r + 1 <= lastRow)
                {
                    var nextTexts = Enumerable.Range(0, colCount).Select(c => ReadCellText(r + 1, c)).ToList();
                    var subHeaderHits = nextTexts.Count(t =>
                    {
                        var n = Normalize(t);
                        return n.Contains("duguje") || n.Contains("potrazuje") || n.Contains("saldo") ||
                               n is "d" or "p" or "dug" or "potr";
                    });

                    if (subHeaderHits >= 2)
                    {
                        isTwoRowHeader = true;
                        combinedHeaders = new List<string>(colCount);
                        var activeGroup = string.Empty;
                        for (var c = 0; c < colCount; c++)
                        {
                            var top = rowTexts[c];
                            var sub = nextTexts[c];
                            if (!string.IsNullOrWhiteSpace(top))
                                activeGroup = top;

                            if (!string.IsNullOrWhiteSpace(sub))
                                combinedHeaders.Add($"{activeGroup} {sub}".Trim());
                            else
                                combinedHeaders.Add(top);
                        }
                    }
                }

                combinedHeaders ??= rowTexts;
                break;
            }

            if (detectedHeaderRow is null || combinedHeaders is null)
            {
                // Fallback na prvi red radi standardne poruke greške
                var firstRowHeaders = Enumerable.Range(0, colCount).Select(c => ReadCellText(firstRow, c)).ToList();
                colIndices = ResolveHeaderIndices(firstRowHeaders, map);
                dataStartRow = firstRow + 1;
            }
            else
            {
                colIndices = ResolveHeaderIndices(combinedHeaders, map);
                dataStartRow = detectedHeaderRow.Value + (isTwoRowHeader ? 2 : 1);
            }
        }

        var rawResult = new List<ParsedTrialBalanceRow>();
        for (var r = dataStartRow; r <= lastRow; r++)
        {
            var rowNum = r;
            var row = BuildRow(
                idx => ReadCellText(rowNum, idx),
                idx => ReadCellDecimal(rowNum, idx),
                colIndices);
            if (row is not null)
                rawResult.Add(row);
        }

        return PostProcessHierarchy(rawResult);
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

        return PostProcessHierarchy(result);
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

        return PostProcessHierarchy(result);
    }

    private sealed record ColumnIndices(int Code, int Name, int OpenD, int OpenP, int PeriodD, int PeriodP, int CloseD, int CloseP);

    private static ColumnIndices DefaultIndices() => new(0, 1, 2, 3, 4, 5, 6, 7);

    private static ColumnIndices ResolveHeaderIndices(List<string> headers, TrialBalanceColumnMap map)
    {
        var used = new HashSet<int>();

        int Find(string? configured, params string[] aliases)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(configured)) candidates.Add(Normalize(configured));
            candidates.AddRange(aliases.Select(Normalize));

            // 1. Tačno poklapanje po prioritetu aliasa
            foreach (var cand in candidates)
            {
                for (var i = 0; i < headers.Count; i++)
                {
                    if (used.Contains(i)) continue;
                    if (Normalize(headers[i]) == cand)
                    {
                        used.Add(i);
                        return i;
                    }
                }
            }

            // 2. Djelimično poklapanje (duži/specifičniji aliasi imaju prednost)
            foreach (var cand in candidates.Where(c => c.Length >= 4))
            {
                for (var i = 0; i < headers.Count; i++)
                {
                    if (used.Contains(i)) continue;
                    if (Normalize(headers[i]).Contains(cand))
                    {
                        used.Add(i);
                        return i;
                    }
                }
            }

            return -1;
        }

        var codeIdx = Find(map.AccountCode, "konto i naziv", "konto", "sifra konta", "accountcode", "account_code", "account");
        var nameIdx = Find(map.AccountName, "naziv konta", "naziv", "opis", "accountname", "account_name");

        // Kod spojenog zaglavlja "KONTO I NAZIV" u koloni A, naziv konta je u sljedećoj koloni (B)
        if (codeIdx >= 0 && nameIdx < 0 && Normalize(headers[codeIdx]).Contains("naziv") && codeIdx + 1 < headers.Count)
        {
            nameIdx = codeIdx + 1;
            used.Add(nameIdx);
        }

        var openD = Find(map.OpenDebit,
            "pocetno stanje duguje", "pocetno stanje d", "pocetno duguje", "pocetno d", "ps duguje", "ps d", "open_d", "opendebit");
        var openP = Find(map.OpenCredit,
            "pocetno stanje potrazuje", "pocetno stanje p", "pocetno potrazuje", "pocetno p", "ps potrazuje", "ps p", "open_p", "opencredit");
        var perD = Find(map.PeriodDebit,
            "tekuci promet duguje", "promet perioda duguje", "promet perioda d", "promet duguje", "promet d", "period_d", "perioddebit", "duguje");
        var perP = Find(map.PeriodCredit,
            "tekuci promet potrazuje", "promet perioda potrazuje", "promet perioda p", "promet potrazuje", "promet p", "period_p", "periodcredit", "potrazuje");
        var closeD = Find(map.CloseDebit,
            "ukupan promet dug.saldo", "ukupan promet dug saldo", "ukupan promet dugovni saldo",
            "zakljucni saldo d", "krajnji saldo d", "saldo duguje", "saldo d", "close_d", "closedebit");
        var closeP = Find(map.CloseCredit,
            "ukupan promet potr.saldo", "ukupan promet potr saldo", "ukupan promet potrazni saldo",
            "zakljucni saldo p", "krajnji saldo p", "saldo potrazuje", "saldo p", "close_p", "closecredit");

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

        // Preskoči eventualne zbirne redove na dnu tabele (UKUPNO, U K U P N O, TOTAL, ZBIR, SVEGA)
        var compactUpper = new string(code.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (compactUpper.StartsWith("UKUPNO") || compactUpper.StartsWith("TOTAL") ||
            compactUpper.StartsWith("ZBIR") || compactUpper.StartsWith("SVEGA") || compactUpper.StartsWith("SUMA"))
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

    /// <summary>
    /// Obrađuje specifičnosti stvarnih ERP bruto bilansa:
    /// 1) Vraća vodeću nulu kontima klase 0 kada je Excel skinuo vodeću nulu (redovi prije klase "0").
    /// 2) Uklanja hijerarhijske međuzbirove (klase, grupe i sintetička konta koja imaju analitičku djecu u fajlu)
    ///    kako bi se izbjeglo dvostruko ili trostruko sabiranje.
    /// </summary>
    private static IReadOnlyList<ParsedTrialBalanceRow> PostProcessHierarchy(List<ParsedTrialBalanceRow> rows)
    {
        if (rows.Count <= 1)
            return rows;

        // 1. Vraćanje vodeće nule za klasu 0 (ako postoji red sa šifrom "0" kao zbir klase 0)
        var classZeroIndex = rows.FindIndex(r => r.AccountCode == "0");
        if (classZeroIndex > 0)
        {
            for (var i = 0; i < classZeroIndex; i++)
            {
                var c = rows[i].AccountCode;
                if (c.Length > 0 && c.All(char.IsDigit) && !c.StartsWith('0'))
                {
                    rows[i] = rows[i] with { AccountCode = "0" + c };
                }
            }
        }

        // 2. Filtriranje roditeljskih međuzbirova (zadržavamo isključivo najniži — listni nivo svakog konta)
        var allCodes = rows.Select(r => r.AccountCode).Distinct(StringComparer.Ordinal).ToList();
        var parentCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in allCodes)
        {
            if (allCodes.Any(other => other.Length > code.Length && other.StartsWith(code, StringComparison.Ordinal)))
            {
                parentCodes.Add(code);
            }
        }

        if (parentCodes.Count == 0)
            return rows;

        return rows.Where(r => !parentCodes.Contains(r.AccountCode)).ToList();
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
