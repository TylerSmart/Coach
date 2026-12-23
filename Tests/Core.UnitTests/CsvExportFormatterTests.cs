using App.Core.Analytics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class CsvExportFormatterTests
{
    [TestMethod]
    public void SerializeRows_QuotesCommasNewlines_AndNeutralizesSpreadsheetFormulas()
    {
        var csv = CsvExportFormatter.SerializeRows(
            ["HabitTitle", "Note"],
            [
                ["Morning, Run", "=HYPERLINK(\"http://evil.example\",\"click\")"],
                ["Read", "+1+2"],
                ["Sleep", "@SUM(A1:A2)"],
                ["Stretch", "-10m"],
                ["Plain", "Clean text with \"quotes\""],
            ]
        );

        StringAssert.Contains(csv, "\"Morning, Run\"");
        StringAssert.Contains(csv, "\"'=HYPERLINK(\"\"http://evil.example\"\",\"\"click\"\")\"");
        StringAssert.Contains(csv, "'+1+2");
        StringAssert.Contains(csv, "'@SUM(A1:A2)");
        StringAssert.Contains(csv, "'-10m");
        StringAssert.Contains(csv, "\"Clean text with \"\"quotes\"\"\"");
    }
}
