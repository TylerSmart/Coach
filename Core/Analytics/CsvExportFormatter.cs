using System.Text;

namespace App.Core.Analytics;

public static class CsvExportFormatter
{
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    public static string SerializeRows(
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string?>> rows
    )
    {
        var sb = new StringBuilder();
        AppendRow(sb, headers);
        foreach (var row in rows)
        {
            AppendRow(sb, row);
        }

        return sb.ToString();
    }

    public static string EscapeField(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var safe = NeutralizeSpreadsheetFormula(raw);
        if (safe.Contains(',') || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r'))
        {
            return $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return safe;
    }

    public static string NeutralizeSpreadsheetFormula(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var trimmedStart = value.TrimStart();
        if (trimmedStart.Length > 0 && Array.IndexOf(FormulaTriggerChars, trimmedStart[0]) >= 0)
        {
            return $"'{value}";
        }

        return value;
    }

    private static void AppendRow(StringBuilder sb, IReadOnlyList<string?> fields)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(EscapeField(fields[i]));
        }

        sb.Append("\r\n");
    }
}
