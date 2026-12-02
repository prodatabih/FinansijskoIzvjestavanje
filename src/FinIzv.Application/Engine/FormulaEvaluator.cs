using System.Globalization;
using System.Text.RegularExpressions;

namespace FinIzv.Application.Engine;

/// <summary>
/// Deterministički decimal evaluator za formule AOP pozicija (npr. "002+003-004", "SUM(002..007)", "MAX0(201-202)").
/// Ne koristi dinamički eval niti floating-point tipove (Zero-Hallucination Math).
/// </summary>
public static partial class FormulaEvaluator
{
    [GeneratedRegex(@"SUM\(\s*([A-Za-z0-9_]+)\s*\.\.\s*([A-Za-z0-9_]+)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex SumRangeRegex();

    [GeneratedRegex(@"MAX0\(([^()]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MaxZeroRegex();

    [GeneratedRegex(@"MIN0\(([^()]+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex MinZeroRegex();

    public static decimal Evaluate(
        string expression,
        IReadOnlyDictionary<string, decimal> aopValues,
        IReadOnlyList<string> orderedAopCodes,
        IReadOnlyDictionary<string, decimal>? specialVariables = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return 0m;

        var expr = expression.Trim();

        // Posebne varijable poput @NET_PROFIT
        if (specialVariables is not null)
        {
            foreach (var kvp in specialVariables)
            {
                expr = expr.Replace(kvp.Key, kvp.Value.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
            }
        }

        // Proširi SUM(A..B) u zbir AOP kodova po redoslijedu šeme
        expr = SumRangeRegex().Replace(expr, match =>
        {
            var startCode = match.Groups[1].Value;
            var endCode = match.Groups[2].Value;

            var startIdx = IndexOf(orderedAopCodes, startCode);
            var endIdx = IndexOf(orderedAopCodes, endCode);

            if (startIdx < 0 || endIdx < 0 || startIdx > endIdx)
                return "0";

            decimal sum = 0m;
            for (var i = startIdx; i <= endIdx; i++)
            {
                if (aopValues.TryGetValue(orderedAopCodes[i], out var val))
                    sum += val;
            }
            return sum.ToString(CultureInfo.InvariantCulture);
        });

        // MAX0(x) = max(0, x) i MIN0(x) = max(0, -x) (za razdvajanje dobitka i gubitka)
        while (MaxZeroRegex().IsMatch(expr))
        {
            expr = MaxZeroRegex().Replace(expr, m =>
            {
                var inner = EvaluateArithmetic(m.Groups[1].Value, aopValues);
                return Math.Max(0m, inner).ToString(CultureInfo.InvariantCulture);
            });
        }

        while (MinZeroRegex().IsMatch(expr))
        {
            expr = MinZeroRegex().Replace(expr, m =>
            {
                var inner = EvaluateArithmetic(m.Groups[1].Value, aopValues);
                return Math.Max(0m, -inner).ToString(CultureInfo.InvariantCulture);
            });
        }

        return Math.Round(EvaluateArithmetic(expr, aopValues), 2, MidpointRounding.AwayFromZero);
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static decimal EvaluateArithmetic(string expr, IReadOnlyDictionary<string, decimal> aopValues)
    {
        var tokens = Tokenize(expr);
        var pos = 0;
        return ParseAddSub(tokens, ref pos, aopValues);
    }

    private static List<string> Tokenize(string expr)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < expr.Length)
        {
            var ch = expr[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }

            if (ch is '+' or '-' or '(' or ')')
            {
                tokens.Add(ch.ToString());
                i++;
                continue;
            }

            var start = i;
            while (i < expr.Length && !char.IsWhiteSpace(expr[i]) && expr[i] is not ('+' or '-' or '(' or ')'))
                i++;
            tokens.Add(expr[start..i]);
        }
        return tokens;
    }

    private static decimal ParseAddSub(List<string> tokens, ref int pos, IReadOnlyDictionary<string, decimal> aopValues)
    {
        var left = ParseUnary(tokens, ref pos, aopValues);
        while (pos < tokens.Count && tokens[pos] is "+" or "-")
        {
            var op = tokens[pos++];
            var right = ParseUnary(tokens, ref pos, aopValues);
            left = op == "+" ? left + right : left - right;
        }
        return left;
    }

    private static decimal ParseUnary(List<string> tokens, ref int pos, IReadOnlyDictionary<string, decimal> aopValues)
    {
        if (pos < tokens.Count && tokens[pos] == "-")
        {
            pos++;
            return -ParsePrimary(tokens, ref pos, aopValues);
        }
        if (pos < tokens.Count && tokens[pos] == "+")
        {
            pos++;
            return ParsePrimary(tokens, ref pos, aopValues);
        }
        return ParsePrimary(tokens, ref pos, aopValues);
    }

    private static decimal ParsePrimary(List<string> tokens, ref int pos, IReadOnlyDictionary<string, decimal> aopValues)
    {
        if (pos >= tokens.Count)
            return 0m;

        var tok = tokens[pos++];
        if (tok == "(")
        {
            var val = ParseAddSub(tokens, ref pos, aopValues);
            if (pos < tokens.Count && tokens[pos] == ")") pos++;
            return val;
        }

        // Prvo provjeri je li AOP kod u rječniku (npr. "002", "101", "205")
        if (aopValues.TryGetValue(tok, out var aopVal))
            return aopVal;

        // Inače numerički literal (npr. zamijenjeni @NET_PROFIT ili rezultat SUM)
        if (decimal.TryParse(tok, NumberStyles.Number, CultureInfo.InvariantCulture, out var literal))
            return literal;

        return 0m;
    }
}
