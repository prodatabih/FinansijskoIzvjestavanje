using FinIzv.Application.Abstractions;
using FinIzv.Domain.Entities;

namespace FinIzv.Application.Engine;

public sealed record TrialBalanceValidationIssue(
    string Severity, // "error" | "warning"
    string Code,
    string? AccountCode,
    string Message);

public sealed record TrialBalanceValidationResult(
    bool IsBalanced,
    ValidationStatus Status,
    decimal TotalOpenDebit,
    decimal TotalOpenCredit,
    decimal TotalPeriodDebit,
    decimal TotalPeriodCredit,
    decimal TotalCloseDebit,
    decimal TotalCloseCredit,
    IReadOnlyList<TrialBalanceValidationIssue> Issues);

/// <summary>
/// Automatska deterministička validacija bruto bilansa pri uvozu (Specifikacija 3.2):
/// - matematička ravnoteža (početno stanje, promet, zaključni saldo),
/// - duplikati i struktura šifre konta,
/// - nelogična salda po kontnom okviru entiteta (FBiH vs RS).
/// </summary>
public static class TrialBalanceValidator
{
    public static TrialBalanceValidationResult Validate(
        IReadOnlyList<ParsedTrialBalanceRow> rows,
        Jurisdiction jurisdiction)
    {
        var issues = new List<TrialBalanceValidationIssue>();

        if (rows.Count == 0)
        {
            issues.Add(new TrialBalanceValidationIssue("error", "EMPTY_FILE", null,
                "Bruto bilans ne sadrži nijednu stavku konta."));
            return new TrialBalanceValidationResult(false, ValidationStatus.Invalid, 0, 0, 0, 0, 0, 0, issues);
        }

        decimal openD = 0m, openP = 0m, periodD = 0m, periodP = 0m, closeD = 0m, closeP = 0m;
        var seenAccounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows)
        {
            var code = row.AccountCode.Trim();
            openD += row.OpenDebit;
            openP += row.OpenCredit;
            periodD += row.PeriodDebit;
            periodP += row.PeriodCredit;
            closeD += row.CloseDebit;
            closeP += row.CloseCredit;

            // Validnost šifre konta
            if (code.Length is < 3 or > 12 || !code.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '.'))
            {
                issues.Add(new TrialBalanceValidationIssue("warning", "INVALID_ACCOUNT_CODE", code,
                    $"Šifra konta '{code}' nema očekivanu dužinu ili format (3–12 znakova)."));
            }

            // Duplikat konta
            if (!seenAccounts.Add(code))
            {
                issues.Add(new TrialBalanceValidationIssue("error", "DUPLICATE_ACCOUNT", code,
                    $"Konto '{code}' se pojavljuje više puta u istom bruto bilansu."));
            }

            // Provjera nelogičnih salda po jurisdikciji
            var netDebit = row.CloseDebit - row.CloseCredit;

            if (jurisdiction == Jurisdiction.RS)
            {
                // RS kontni okvir: 24* gotovina/blagajna/banka, 43* dobavljači
                if (code.StartsWith("24", StringComparison.Ordinal) && netDebit < 0m)
                {
                    issues.Add(new TrialBalanceValidationIssue("warning", "ILLOGICAL_CASH_CREDIT", code,
                        $"Konto gotovine '{code}' ({row.AccountName}) ima potražni zaključni saldo ({Math.Abs(netDebit):N2})."));
                }
                if (code.StartsWith("43", StringComparison.Ordinal) && netDebit > 0m)
                {
                    issues.Add(new TrialBalanceValidationIssue("warning", "ILLOGICAL_PAYABLE_DEBIT", code,
                        $"Konto dobavljača '{code}' ({row.AccountName}) ima dugovni zaključni saldo ({netDebit:N2}) — provjerite reklasifikaciju na avanse."));
                }
            }
            else
            {
                // FBiH / Brčko kontni okvir: 20* gotovina/blagajna/banka, 432* dobavljači
                if (code.StartsWith("20", StringComparison.Ordinal) && netDebit < 0m)
                {
                    issues.Add(new TrialBalanceValidationIssue("warning", "ILLOGICAL_CASH_CREDIT", code,
                        $"Konto gotovine/blagajne '{code}' ({row.AccountName}) ima potražni zaključni saldo ({Math.Abs(netDebit):N2})."));
                }
                if (code.StartsWith("432", StringComparison.Ordinal) && netDebit > 0m)
                {
                    issues.Add(new TrialBalanceValidationIssue("warning", "ILLOGICAL_PAYABLE_DEBIT", code,
                        $"Konto dobavljača '{code}' ({row.AccountName}) ima dugovni zaključni saldo ({netDebit:N2}) — provjerite analitičko razdvajanje ili avanse."));
                }
            }
        }

        openD = Math.Round(openD, 2);
        openP = Math.Round(openP, 2);
        periodD = Math.Round(periodD, 2);
        periodP = Math.Round(periodP, 2);
        closeD = Math.Round(closeD, 2);
        closeP = Math.Round(closeP, 2);

        var openDiff = openD - openP;
        var periodDiff = periodD - periodP;
        var closeDiff = closeD - closeP;

        if (openDiff != 0m)
        {
            issues.Add(new TrialBalanceValidationIssue("error", "OPEN_UNBALANCED", null,
                $"Početno stanje nije u ravnoteži: Duguje ({openD:N2}) ≠ Potražuje ({openP:N2}), razlika {openDiff:N2}."));
        }
        if (periodDiff != 0m)
        {
            issues.Add(new TrialBalanceValidationIssue("error", "PERIOD_UNBALANCED", null,
                $"Promet perioda nije u ravnoteži: Duguje ({periodD:N2}) ≠ Potražuje ({periodP:N2}), razlika {periodDiff:N2}."));
        }
        if (closeDiff != 0m)
        {
            issues.Add(new TrialBalanceValidationIssue("error", "CLOSE_UNBALANCED", null,
                $"Zaključni saldo nije u ravnoteži: Duguje ({closeD:N2}) ≠ Potražuje ({closeP:N2}), razlika {closeDiff:N2}."));
        }

        var isBalanced = openDiff == 0m && periodDiff == 0m && closeDiff == 0m;
        var hasErrors = issues.Any(i => i.Severity == "error");
        var hasWarnings = issues.Any(i => i.Severity == "warning");

        var status = hasErrors
            ? ValidationStatus.Invalid
            : hasWarnings
                ? ValidationStatus.Warnings
                : ValidationStatus.Valid;

        return new TrialBalanceValidationResult(
            isBalanced, status, openD, openP, periodD, periodP, closeD, closeP, issues);
    }
}
