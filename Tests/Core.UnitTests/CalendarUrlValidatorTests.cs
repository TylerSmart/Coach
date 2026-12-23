using App.Core.Exceptions;
using App.Core.Scheduling;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class CalendarUrlValidatorTests
{
    [TestMethod]
    public void ValidateSyntax_BlocksPrivateLoopbackMetadataAndInvalidSchemes()
    {
        string[] blocked =
        [
            "",
            "ftp://calendar.example.com/feed.ics",
            "file:///etc/passwd",
            "http://localhost/cal.ics",
            "https://myserver.local/cal.ics",
            "https://127.0.0.1/cal.ics",
            "http://10.0.0.5/cal.ics",
            "http://172.16.4.12/cal.ics",
            "http://192.168.1.50/cal.ics",
            "http://169.254.169.254/latest/meta-data/",
            "http://[::1]/cal.ics",
            "https://user:pass@calendar.example.com/feed.ics",
        ];

        foreach (var candidate in blocked)
        {
            Assert.Throws<DomainValidationException>(
                () => CalendarUrlValidator.ValidateSyntax(candidate),
                $"Expected URL '{candidate}' to be rejected."
            );
        }
    }

    [TestMethod]
    public void ValidateSyntax_AllowsValidPublicHttpsAndMasksPath()
    {
        var uri = CalendarUrlValidator.ValidateSyntax(
            "https://calendar.example.com/ical/secret-token-value-12345/basic.ics"
        );
        Assert.AreEqual("calendar.example.com", uri.Host);

        var masked = CalendarUrlValidator.MaskUrl(uri.ToString());
        Assert.StartsWith("https://calendar.example.com/", masked);
        Assert.IsFalse(masked.Contains("secret-token-value", StringComparison.Ordinal));
    }
}
