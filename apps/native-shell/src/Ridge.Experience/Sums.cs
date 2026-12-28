using System.Globalization;

namespace Ridge.Experience;

/// <summary>The answer to a sum typed in the palette. It is worked out here and goes nowhere until it is copied.</summary>
public sealed record Sum(string Answer)
{
    private const int Longest = 100;

    /// <summary>Null unless the whole text is a sum with at least one operator and an answer.</summary>
    public static Sum? Read(string? typed)
    {
        var text = (typed ?? "").Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace(" ", "").TrimEnd('=');
        if (text.Length is 0 or > Longest || text.Any(c => !(char.IsAsciiDigit(c) || "+-*/().".Contains(c))) || text[1..].All(c => !"+-*/".Contains(c))) return null;
        try
        {
            var at = 0;
            var answer = Added(text, ref at);
            return at == text.Length ? new(Math.Round(answer, 10).ToString("0.##########", CultureInfo.InvariantCulture)) : null;
        }
        catch (Exception wrong) when (wrong is FormatException or DivideByZeroException or OverflowException) { return null; }
    }

    private static decimal Added(string text, ref int at)
    {
        var sum = Multiplied(text, ref at);
        while (at < text.Length && text[at] is '+' or '-')
            sum = text[at++] == '+' ? sum + Multiplied(text, ref at) : sum - Multiplied(text, ref at);
        return sum;
    }

    private static decimal Multiplied(string text, ref int at)
    {
        var product = Single(text, ref at);
        while (at < text.Length && text[at] is '*' or '/')
            product = text[at++] == '*' ? product * Single(text, ref at) : product / Single(text, ref at);
        return product;
    }

    private static decimal Single(string text, ref int at)
    {
        if (at >= text.Length) throw new FormatException();
        if (text[at] == '-') { at++; return -Single(text, ref at); }
        if (text[at] == '(')
        {
            at++;
            var inside = Added(text, ref at);
            if (at >= text.Length || text[at++] != ')') throw new FormatException();
            return inside;
        }
        var from = at;
        while (at < text.Length && (char.IsAsciiDigit(text[at]) || text[at] == '.')) at++;
        return decimal.Parse(text[from..at], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }
}
