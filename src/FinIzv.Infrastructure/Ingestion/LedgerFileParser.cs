using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;

namespace FinIzv.Infrastructure.Ingestion;

/// <summary>
/// Parser analitičkih kartica konta za XLSX i CSV fajlove (podržava dd.MM.yyyy, ISO datume i BH decimale).
/// </summary>
public sealed class LedgerFileParser : ILedgerFileParser
{
    public IReadOnlyList<ParsedLedgerRow> Parse(Stream fileStream, string fileName, string delimiter = ";", string decimalSeparator = ",")
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => ParseXlsx(fileStream, decimalSeparator),
            ".csv" or ".txt" or ".tsv" => ParseCsv(fileStream, delimiter, decimalSeparator),
            _ => throw DomainException.Validation("UNSUPPORTED_LEDGER_FORMAT",
                "Podržani formati kartica konta su XLSX i CSV.")
        };
    }

    private static IReadOnlyList<ParsedLedgerRow> ParseXlsx(Stream stream, string decimalSeparator)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.FirstOrDefault()
            ?? throw DomainException.Validation("EMPTY_WORKBOOK", "Excel fajl ne sadrži nijedan radni list.");

        var range = ws.RangeUsed();
        if (range is null) return [];

        var allRows = range.Rows().ToList();
        if (allRows.Count < 2) return [];

        var idx = ResolveHeaders(allRows[0].Cells().Select(c => c.GetString()).ToList());
        var result = new List<ParsedLedgerRow>();

        for (var r = 1; r < allRows.Count; r++)
        {
            var cells = allRows[r].Cells().ToList();
            string GetStr(int i) => i >= 0 && i < cells.Count ? cells[i].GetFormattedString().Trim() : string.Empty;
            decimal GetDec(int i)
            {
                if (i < 0 || i >= cells.Count) return 0m;
                var cell = cells[i];
                if (cell.DataType == XLDataType.Number) return Math.Round((decimal)cell.GetDouble(), 2);
                return TrialBalanceFileParser.ParseDecimal(cell.GetFormattedString(), decimalSeparator);
            }
            DateOnly? GetDate(int i)
            {
                if (i < 0 || i >= cells.Count) return null;
                var cell = cells[i];
                if (cell.DataType == XLDataType.DateTime) return DateOnly.FromDateTime(cell.GetDateTime());
                return ParseFlexibleDate(cell.GetFormattedString());
            }

            var row = BuildRow(GetStr, GetDec, GetDate, idx);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private static IReadOnlyList<ParsedLedgerRow> ParseCsv(Stream stream, string delimiter, string decimalSeparator)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
        }
        if (lines.Count < 2) return [];

        var sep = string.IsNullOrEmpty(delimiter) ? ';' : delimiter[0];
        if (!lines[0].Contains(sep))
        {
            if (lines[0].Contains(';')) sep = ';';
            else if (lines[0].Contains('\t')) sep = '\t';
            else if (lines[0].Contains(',')) sep = ',';
        }

        var idx = ResolveHeaders(SplitLine(lines[0], sep));
        var result = new List<ParsedLedgerRow>();

        for (var i = 1; i < lines.Count; i++)
        {
            var cols = SplitLine(lines[i], sep);
            string GetStr(int c) => c >= 0 && c < cols.Count ? cols[c].Trim() : string.Empty;
            decimal GetDec(int c) => c >= 0 && c < cols.Count ? TrialBalanceFileParser.ParseDecimal(cols[c], decimalSeparator) : 0m;
            DateOnly? GetDate(int c) => c >= 0 && c < cols.Count ? ParseFlexibleDate(cols[c]) : null;

            var row = BuildRow(GetStr, GetDec, GetDate, idx);
            if (row is not null) result.Add(row);
        }

        return result;
    }

    private sealed record ColIdx(
        int Account, int PostDate, int DocDate, int DueDate, int DocNum,
        int PartnerId, int PartnerName, int Desc, int Debit, int Credit, int Balance,
        int CostCenter, int ProfitCenter, int ProjectCode);

    private static ColIdx ResolveHeaders(List<string> headers)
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

        var acc = Find("konto", "accountcode", "account_code", "sifra konta");
        if (acc < 0)
            throw DomainException.Validation("LEDGER_MISSING_ACCOUNT", "Kartica konta mora sadržavati kolonu 'Konto'.");

        return new ColIdx(
            Account: acc,
            PostDate: Find("datum knjizenja", "postingdate", "posting_date", "datum"),
            DocDate: Find("datum dokumenta", "documentdate", "doc_date"),
            DueDate: Find("datum valute", "valuta", "duedate", "due_date", "dospijece"),
            DocNum: Find("broj naloga", "nalog", "temeljnica", "dokument", "docnumber", "doc_number"),
            PartnerId: Find("partner id", "partner_id", "jib partnera", "sifra partnera"),
            PartnerName: Find("partner", "naziv partnera", "partner_name", "komitent", "kupac", "dobavljac"),
            Desc: Find("opis", "description", "napomena", "tekst"),
            Debit: Find("duguje", "debit"),
            Credit: Find("potrazuje", "credit"),
            Balance: Find("saldo", "balance", "runningbalance"),
            CostCenter: Find("mjesto troska", "mesto troska", "mt", "troskovni centar", "cost_center", "costcenter", "org jedinica", "sektor"),
            ProfitCenter: Find("profitni centar", "pc", "poslovna jedinica", "pj", "poslovnica", "profit_center", "profitcenter"),
            ProjectCode: Find("projekat", "project", "project_code", "sifra projekta"));
    }

    private static ParsedLedgerRow? BuildRow(Func<int, string> getStr, Func<int, decimal> getDec, Func<int, DateOnly?> getDate, ColIdx idx)
    {
        var acc = getStr(idx.Account);
        if (string.IsNullOrWhiteSpace(acc) || acc.StartsWith("UKUPNO", StringComparison.OrdinalIgnoreCase))
            return null;

        var postDate = getDate(idx.PostDate) ?? DateOnly.FromDateTime(DateTime.Today);
        var debit = getDec(idx.Debit);
        var credit = getDec(idx.Credit);
        var bal = idx.Balance >= 0 ? getDec(idx.Balance) : Math.Round(debit - credit, 2);

        static string? CleanOpt(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        return new ParsedLedgerRow(
            acc,
            postDate,
            getDate(idx.DocDate),
            getDate(idx.DueDate),
            getStr(idx.DocNum),
            idx.PartnerId >= 0 ? CleanOpt(getStr(idx.PartnerId)) : null,
            idx.PartnerName >= 0 ? CleanOpt(getStr(idx.PartnerName)) : null,
            getStr(idx.Desc),
            debit,
            credit,
            bal,
            idx.CostCenter >= 0 ? CleanOpt(getStr(idx.CostCenter)) : null,
            idx.ProfitCenter >= 0 ? CleanOpt(getStr(idx.ProfitCenter)) : null,
            idx.ProjectCode >= 0 ? CleanOpt(getStr(idx.ProjectCode)) : null);
    }

    private static DateOnly? ParseFlexibleDate(string raw)
    {
        var s = raw?.Trim().TrimEnd('.') ?? string.Empty;
        if (string.IsNullOrEmpty(s)) return null;

        string[] formats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "dd.MM.yy", "d.M.yy"];
        if (DateOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return d;

        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return DateOnly.FromDateTime(dt);

        return null;
    }

    private static List<string> SplitLine(string line, char sep)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"') inQuotes = !inQuotes;
            else if (c == sep && !inQuotes) { cols.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cols.Add(sb.ToString());
        return cols;
    }

    private static string Normalize(string input) =>
        input.Trim().ToLowerInvariant()
            .Replace("č", "c").Replace("ć", "c").Replace("š", "s").Replace("ž", "z").Replace("đ", "d");
}
