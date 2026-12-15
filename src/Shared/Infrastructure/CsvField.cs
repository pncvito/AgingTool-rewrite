using System.Text;

namespace AgingTool.Shared.Infrastructure;

/// <summary>
/// CSV field escaping. SPEC 6.4 / AC-35.1: quote RFC 4180 specials, and prefix
/// formula-injection leads (<c>=</c> <c>+</c> <c>-</c> <c>@</c>, Tab, CR) with an apostrophe.
/// CSV files are written with <see cref="Utf8Bom"/>.
/// </summary>
public static class CsvField
{
    public static Encoding Utf8Bom { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public static string Escape(string? field)
    {
        var value = field ?? string.Empty;
        if (value.Length > 0 && IsFormulaLead(value[0]))
        {
            value = "'" + value;
        }

        if (!NeedsQuotes(value))
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static bool IsFormulaLead(char value) =>
        value is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static bool NeedsQuotes(string value)
    {
        foreach (var character in value)
        {
            if (character is ',' or '"' or '\r' or '\n')
            {
                return true;
            }
        }

        return false;
    }
}
