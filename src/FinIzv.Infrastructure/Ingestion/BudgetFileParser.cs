using System.Text;
using ClosedXML.Excel;
using FinIzv.Application.Abstractions;
using FinIzv.Application.Engine;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;

namespace FinIzv.Infrastructure.Ingestion;

/// <summary>
/// Parser XLSX/CSV budžeta (podržava 12 mjesečnih kolona Jan–Dec / M01–M12 ili jednu godišnju kolonu sa automatskom raspodjelom).
/// </summary>
public sealed class BudgetFileParser : IBudgetFileParser
{
    private static readonly string[][] MonthAliases =
    [
        ["m01", "m1", "jan", "januar", "01", "1"],
        ["m02", "m2", "feb", "februar", "02", "2"],
        ["m03", "m3", "mar", "mart", "03", "3"],
        ["m04", "m4", "apr", "april", "04", "4"],
        ["m05", "m5", "maj", "may", "05", "5"],
        ["m06", "m6", "jun", "juni", "06", "6"],
        ["m07", "m7", "jul", "juli", "07", "7"],
        ["m08", "m8", "avg", "aug", "avgust", "august", "08", "8"],
        ["m09", "m9", "sep", "septembar", "09", "9"],
        ["m10", "okt", "oct", "oktobar", "10"],
        ["m11", "nov", "novembar", "11"],
        ["m12", "dec", "decembar", "12"]
    ];

    public IReadOnlyList<ParsedBudgetLineRow> Parse(Stream fileStream, string fileName)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ParseXlsx(fileStream),
            ".csv" or ".txt" or ".tsv" => ParseCsv(fileStream),
            _ => throw DomainException.Validation("UNSUPPORTED_BUDGET_FORMAT",
                "Podržani formati budžeta su XLSX i CSV.")
        };
    }

    private static IReadOnlyList<ParsedBudgetLineRow> ParseXlsx(Stream stream)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.FirstOrDefault()
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl budžeta nema nijedan radni list.");

        var range = ws.RangeUsed();
        if (range is null) return [];

        var allRows = range.Rows().ToList();
        if (allRows.Count < 2) return [];

        var headers = allRows[0].Cells().Select(c => c.GetString()).ToList();
        var map = ResolveHeaders(headers);
        var result = new List<ParsedBudgetLineRow>();

        for (var r = 1; r < allRows.Count; r++)
        {
            var cells = allRows[r].Cells().ToList();
            string GetStr(int i) => i >= 0 && i < cells.Count ? cells[i].GetFormattedString().Trim() : string.Empty;
            decimal GetDec(int i)
            {
                if (i < 0 || i >= cells.Count) return 0m;
                var c = cells[i];
                if (c.DataType == XLDataType.Number) return Math.Round((decimal)c.GetDouble(), 2);
                return TrialBalanceFileParser.ParseDecimal(c.GetFormattedString(), ",");
            }

            var row = BuildRow(GetStr, GetDec, map);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private static IReadOnlyList<ParsedBudgetLineRow> ParseCsv(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
        }
        if (lines.Count < 2) return [];

        var sep = lines[0].Contains(';') ? ';' : lines[0].Contains('\t') ? '\t' : ',';
        var map = ResolveHeaders(SplitCsv(lines[0], sep));
        var result = new List<ParsedBudgetLineRow>();

        for (var i = 1; i < lines.Count; i++)
        {
            var cols = SplitCsv(lines[i], sep);
            string GetStr(int c) => c >= 0 && c < cols.Count ? cols[c].Trim() : string.Empty;
            decimal GetDec(int c) => c >= 0 && c < cols.Count ? TrialBalanceFileParser.ParseDecimal(cols[c], ",") : 0m;

            var row = BuildRow(GetStr, GetDec, map);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private sealed record HeaderMap(int TargetType, int TargetCode, int TargetLabel, int Dimension, int Annual, int[] Months);

    private static HeaderMap ResolveHeaders(List<string> headers)
    {
        int Find(params string[] aliases)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                var h = Normalize(headers[i]);
                if (aliases.Contains(h)) return i;
            }
            for (var i = 0; i < headers.Count; i++)
            {
                var h = Normalize(headers[i]);
                if (aliases.Any(a => a.Length >= 4 && h.Contains(a))) return i;
            }
            return -1;
        }

        var codeIdx = Find("sifra", "konto", "kategorija", "targetcode", "target_code", "code", "pozicija");
        if (codeIdx < 0)
            throw DomainException.Validation("BUDGET_MISSING_CODE",
                "Fajl budžeta mora sadržavati kolonu 'Kategorija', 'Konto' ili 'Šifra'.");

        var months = new int[12];
        var anyMonth = false;
        for (var m = 0; m < 12; m++)
        {
            months[m] = Find(MonthAliases[m]);
            if (months[m] >= 0) anyMonth = true;
        }

        var annualIdx = Find("godisnje", "godisnji", "ukupno", "annual", "total", "plan");
        if (!anyMonth && annualIdx < 0)
            throw DomainException.Validation("BUDGET_MISSING_AMOUNTS",
                "Fajl budžeta mora sadržavati mjesečne kolone (Jan–Dec / M01–M12) ili godišnju kolonu ('Godišnje' / 'Ukupno').");

        return new HeaderMap(
            TargetType: Find("tip", "vrsta", "targettype", "target_type"),
            TargetCode: codeIdx,
            TargetLabel: Find("naziv", "opis", "label", "targetlabel", "target_label"),
            Dimension: Find("dimenzija", "profitni centar", "mjesto troska", "dimension"),
            Annual: annualIdx,
            Months: months);
    }

    private static ParsedBudgetLineRow? BuildRow(Func<int, string> getStr, Func<int, decimal> getDec, HeaderMap map)
    {
        var code = getStr(map.TargetCode).Trim();
        if (string.IsNullOrWhiteSpace(code) || code.StartsWith("UKUPNO", StringComparison.OrdinalIgnoreCase))
            return null;

        var typeRaw = getStr(map.TargetType);
        BudgetTargetType targetType;
        if (typeRaw.Contains("konto", StringComparison.OrdinalIgnoreCase) ||
            typeRaw.Contains("account", StringComparison.OrdinalIgnoreCase) ||
            code.All(char.IsDigit))
        {
            targetType = BudgetTargetType.AccountPrefix;
        }
        else
        {
            targetType = BudgetTargetType.PnlCategory;
            code = code.ToUpperInvariant();
        }

        var label = getStr(map.TargetLabel);
        if (string.IsNullOrWhiteSpace(label))
        {
            label = targetType == BudgetTargetType.PnlCategory
                ? ManagementPnlEngine.CategoryMetadata.FirstOrDefault(c => c.Code == code).Label ?? code
                : $"Konto {code}*";
        }

        var dim = map.Dimension >= 0 ? getStr(map.Dimension) : null;
        if (string.IsNullOrWhiteSpace(dim)) dim = null;

        var mVals = new decimal[12];
        var anyMonthCol = map.Months.Any(i => i >= 0);
        if (anyMonthCol)
        {
            for (var i = 0; i < 12; i++)
                mVals[i] = map.Months[i] >= 0 ? getDec(map.Months[i]) : 0m;
        }

        if ((!anyMonthCol || mVals.All(v => v == 0m)) && map.Annual >= 0)
        {
            var ann = getDec(map.Annual);
            if (ann != 0m)
                mVals = BudgetAndForecastEngine.DistributeAnnualAmount(ann);
        }

        return new ParsedBudgetLineRow(
            targetType, code, label, dim,
            mVals[0], mVals[1], mVals[2], mVals[3],
            mVals[4], mVals[5], mVals[6], mVals[7],
            mVals[8], mVals[9], mVals[10], mVals[11]);
    }

    private static List<string> SplitCsv(string line, char sep)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        foreach (var c in line)
        {
            if (c == '"') inQuotes = !inQuotes;
            else if (c == sep && !inQuotes) { cols.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cols.Add(sb.ToString());
        return cols;
    }

    private static string Normalize(string s) =>
        s.Trim().ToLowerInvariant()
            .Replace("č", "c").Replace("ć", "c").Replace("š", "s").Replace("ž", "z").Replace("đ", "d");
}
