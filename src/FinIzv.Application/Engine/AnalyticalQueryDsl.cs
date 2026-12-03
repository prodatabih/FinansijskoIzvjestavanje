using System.Globalization;
using System.Text.RegularExpressions;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

/// <summary>
/// Sigurni, tipizirani read-only analitički DSL za ad-hoc upite ("Pitaj podatke").
/// Nikada se ne prevodi u proizvoljni SQL — izvršava se isključivo kroz tipizirane EF Core upite nad tenant podacima.
/// </summary>
public sealed record AnalyticalQueryDsl(
    string Dataset = "trial_balance", // "trial_balance" | "ledger"
    Guid? FiscalPeriodId = null,
    int? Year = null,
    IReadOnlyList<string>? AccountPrefixes = null,
    string? PartnerContains = null,
    string? DescriptionContains = null,
    DateOnly? DateFrom = null,
    DateOnly? DateTo = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    string GroupBy = "account", // "none" | "account" | "account_class" | "month" | "partner" | "period"
    string Metric = "net_balance", // "net_balance" | "debit" | "credit" | "abs_balance" | "count"
    string SortDirection = "desc", // "desc" | "asc"
    int Limit = 100)
{
    public static readonly HashSet<string> AllowedDatasets = ["trial_balance", "ledger"];
    public static readonly HashSet<string> AllowedGroupBy = ["none", "account", "account_class", "month", "partner", "period"];
    public static readonly HashSet<string> AllowedMetrics = ["net_balance", "debit", "credit", "abs_balance", "count"];

    /// <summary>
    /// Normalizuje i ograničava sve parametre DSL-a (zaštita od nevalidnih ili prevelikih upita).
    /// </summary>
    public AnalyticalQueryDsl Normalize()
    {
        var dataset = Dataset?.Trim().ToLowerInvariant() ?? "trial_balance";
        if (!AllowedDatasets.Contains(dataset))
            dataset = "trial_balance";

        var groupBy = GroupBy?.Trim().ToLowerInvariant() ?? "account";
        if (!AllowedGroupBy.Contains(groupBy))
            groupBy = "account";

        // Bruto bilans nema partnere niti dnevne mjesece knjiženja; fallback na period/konto.
        if (dataset == "trial_balance" && groupBy is "partner" or "month")
            groupBy = "account";

        var metric = Metric?.Trim().ToLowerInvariant() ?? "net_balance";
        if (!AllowedMetrics.Contains(metric))
            metric = "net_balance";

        var sortDir = string.Equals(SortDirection, "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc";

        var prefixes = (AccountPrefixes ?? [])
            .Select(p => Regex.Replace(p?.Trim() ?? string.Empty, @"[^0-9A-Za-z]", string.Empty))
            .Where(p => p.Length is >= 1 and <= 12)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();

        return new AnalyticalQueryDsl(
            Dataset: dataset,
            FiscalPeriodId: FiscalPeriodId,
            Year: Year is >= 2000 and <= 2100 ? Year : null,
            AccountPrefixes: prefixes,
            PartnerContains: string.IsNullOrWhiteSpace(PartnerContains) ? null : PartnerContains.Trim()[..Math.Min(100, PartnerContains.Trim().Length)],
            DescriptionContains: string.IsNullOrWhiteSpace(DescriptionContains) ? null : DescriptionContains.Trim()[..Math.Min(100, DescriptionContains.Trim().Length)],
            DateFrom: DateFrom,
            DateTo: DateTo,
            MinAmount: MinAmount is >= 0m ? Math.Round(MinAmount.Value, 2) : null,
            MaxAmount: MaxAmount is >= 0m ? Math.Round(MaxAmount.Value, 2) : null,
            GroupBy: groupBy,
            Metric: metric,
            SortDirection: sortDir,
            Limit: Math.Clamp(Limit <= 0 ? 100 : Limit, 1, 500));
    }

    /// <summary>
    /// Deterministički bosanski NL-u-DSL parser (koristi se u Mock modu ili kao fallback kada LLM ne vrati validan DSL).
    /// </summary>
    public static AnalyticalQueryDsl ParseNaturalLanguageFallback(
        string question,
        Guid? defaultFiscalPeriodId = null,
        Jurisdiction jurisdiction = Jurisdiction.FBiH)
    {
        var q = (question ?? string.Empty).Trim();
        var lower = q.ToLowerInvariant();

        // 1. Izvuci godinu (npr. 2024, 2025)
        int? year = null;
        var yearMatch = Regex.Match(lower, @"\b(20\d{2})\b");
        if (yearMatch.Success && int.TryParse(yearMatch.Groups[1].Value, out var parsedYear))
            year = parsedYear;

        // 2. Izvuci eksplicitne prefikse konta (konto 53, konta 530, klasa 5)
        var prefixes = new List<string>();
        foreach (Match m in Regex.Matches(lower, @"\b(?:konto|konta|kontu|kontima)\s+(\d{1,6})\b"))
            prefixes.Add(m.Groups[1].Value);
        foreach (Match m in Regex.Matches(lower, @"\b(?:klasa|klase|klasi)\s+(\d)\b"))
            prefixes.Add(m.Groups[1].Value);

        // 3. Semantičko mapiranje ključnih riječi na kontni okvir (FBiH / RS)
        if (prefixes.Count == 0)
        {
            if (ContainsAny(lower, "marketing", "reklam", "oglas", "uslug"))
                prefixes.Add("53");
            if (ContainsAny(lower, "plat", "zarad", "ličn", "licn"))
                prefixes.Add("52");
            if (ContainsAny(lower, "amortiz"))
                prefixes.Add("54");
            if (ContainsAny(lower, "materijal", "energij", "goriv"))
                prefixes.Add("51");
            if (ContainsAny(lower, "prihod", "prodaj", "promet"))
            {
                prefixes.Add("60");
                prefixes.Add("61");
            }
            if (ContainsAny(lower, "kupc", "kupac", "potraživ", "potraziv"))
                prefixes.Add(jurisdiction == Jurisdiction.RS ? "20" : "21");
            if (ContainsAny(lower, "dobavlj", "obavez"))
                prefixes.Add("43");
            if (ContainsAny(lower, "gotovin", "novac", "bank", "žiro", "ziro"))
                prefixes.Add(jurisdiction == Jurisdiction.RS ? "24" : "20");
            if (prefixes.Count == 0 && ContainsAny(lower, "trošk", "trosk", "rashod"))
                prefixes.Add("5");
        }

        // 4. Pragovi iznosa (preko 1.000 KM / iznad 500 / veći od 2000 / ispod 500)
        decimal? minAmount = null;
        decimal? maxAmount = null;
        var minMatch = Regex.Match(lower, @"(?:preko|iznad|ve[ćc][iaeu]?\s+od|minimalno|najmanje|>=?)\s*([\d\.,]+)");
        if (minMatch.Success)
            minAmount = ParseBosnianAmount(minMatch.Groups[1].Value);

        var maxMatch = Regex.Match(lower, @"(?:ispod|manj[iaeu]?\s+od|maksimalno|najvi[šs]e|<=?)\s*([\d\.,]+)");
        if (maxMatch.Success)
            maxAmount = ParseBosnianAmount(maxMatch.Groups[1].Value);

        // 5. Limit (top 10, prvih 5, najvećih 15)
        var limit = 100;
        var topMatch = Regex.Match(lower, @"\b(?:top|prvih|najve[ćc]ih|najmanjih)\s+(\d{1,3})\b");
        if (topMatch.Success && int.TryParse(topMatch.Groups[1].Value, out var parsedLimit))
            limit = Math.Clamp(parsedLimit, 1, 500);

        // 6. Dataset (ledger vs trial_balance)
        var wantsLedger = ContainsAny(lower,
            "kartic", "knjiženj", "knjizenj", "transakcij", "stavk", "faktur", "račun", "racun",
            "nalog", "partner", "dobavljač", "dobavljac", "kupac", "kupc", "po mjesecima", "mjesecima", "mjesečn", "mjesecn");
        var wantsTrialBalance = ContainsAny(lower, "bruto bilans", "zaključn", "zakljucn", "bilans", "po klasama");

        var dataset = wantsTrialBalance && !ContainsAny(lower, "po mjesecima", "partner", "kartic", "knjiženj", "knjizenj")
            ? "trial_balance"
            : (wantsLedger ? "ledger" : "trial_balance");

        // 7. Grupisanje
        string groupBy;
        if (ContainsAny(lower, "po mjesec", "mjesečn", "mjesecn"))
        {
            dataset = "ledger";
            groupBy = "month";
        }
        else if (ContainsAny(lower, "po partner", "po kupc", "po dobavljač", "po dobavljac", "najveći dobavljač", "najveci dobavljac", "najveći kupc", "najveci kupc"))
        {
            dataset = "ledger";
            groupBy = "partner";
        }
        else if (ContainsAny(lower, "po klas"))
        {
            groupBy = "account_class";
        }
        else if (ContainsAny(lower, "po period"))
        {
            groupBy = "period";
        }
        else if (ContainsAny(lower, "sve stavk", "sva knjiženj", "sva knjizenj", "sve transakcij", "pojedinačn", "pojedinacn", "detaljn"))
        {
            dataset = "ledger";
            groupBy = "none";
        }
        else
        {
            groupBy = "account";
        }

        // 8. Metrika i sortiranje
        var metric = ContainsAny(lower, "broj knjiženj", "broj stavk", "koliko")
            ? "count"
            : ContainsAny(lower, "dugovn", "duguje")
                ? "debit"
                : ContainsAny(lower, "potražn", "potrazn", "potražuje", "potrazuje")
                    ? "credit"
                    : "abs_balance";

        var sortDir = ContainsAny(lower, "najmanj", "rastu", "od najmanj") ? "asc" : "desc";

        // 9. Opis (npr. "za gorivo", "opis: najam")
        string? descriptionContains = null;
        var descMatch = Regex.Match(q, @"(?:opis[:\s]+|sadr[žz]i\s+)[""']?([^""',;\n]{2,50})[""']?", RegexOptions.IgnoreCase);
        if (descMatch.Success)
            descriptionContains = descMatch.Groups[1].Value.Trim();

        // 10. Partner (npr. "partner: Elektroprivreda")
        string? partnerContains = null;
        var partnerMatch = Regex.Match(q, @"(?:partner[:\s]+|za\s+partnera\s+)[""']?([^""',;\n]{2,60})[""']?", RegexOptions.IgnoreCase);
        if (partnerMatch.Success)
        {
            dataset = "ledger";
            partnerContains = partnerMatch.Groups[1].Value.Trim();
        }

        return new AnalyticalQueryDsl(
            Dataset: dataset,
            FiscalPeriodId: year.HasValue ? null : defaultFiscalPeriodId,
            Year: year,
            AccountPrefixes: prefixes,
            PartnerContains: partnerContains,
            DescriptionContains: descriptionContains,
            MinAmount: minAmount,
            MaxAmount: maxAmount,
            GroupBy: groupBy,
            Metric: metric,
            SortDirection: sortDir,
            Limit: limit).Normalize();
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));

    private static decimal? ParseBosnianAmount(string raw)
    {
        var s = raw.Trim();
        if (string.IsNullOrEmpty(s))
            return null;

        // Ako ima tačku kao separator hiljada (npr. 1.000 ili 12.500,50)
        if (s.Contains(',') && s.Contains('.'))
        {
            s = s.Replace(".", string.Empty).Replace(",", ".");
        }
        else if (s.Contains(','))
        {
            s = s.Replace(",", ".");
        }
        else if (Regex.IsMatch(s, @"^\d{1,3}(\.\d{3})+$"))
        {
            s = s.Replace(".", string.Empty);
        }

        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var val)
            ? Math.Round(val, 2)
            : null;
    }
}
