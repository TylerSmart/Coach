using App.Core.Authentication;
using App.Core.Scheduling;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class GoogleCalendarOptionsTests
{
    [TestMethod]
    public void ApplyGoogleOidcFallback_ReusesGoogleOidcCredentials_ByAuthority()
    {
        var calendar = new GoogleCalendarOptions();
        var oidc = new OidcOptions
        {
            Enabled = true,
            Authority = "https://accounts.google.com",
            ClientId = "  my-oidc-id  ",
            ClientSecret = "  my-oidc-secret  ",
        };

        calendar.ApplyGoogleOidcFallback(oidc);

        Assert.IsTrue(calendar.IsConfigured);
        Assert.AreEqual("my-oidc-id", calendar.ClientId);
        Assert.AreEqual("my-oidc-secret", calendar.ClientSecret);
    }

    [TestMethod]
    public void ApplyGoogleOidcFallback_ReusesGoogleOidcCredentials_ByClientIdSuffix()
    {
        var calendar = new GoogleCalendarOptions();
        var oidc = new OidcOptions
        {
            Enabled = true,
            ClientId = "12345.apps.googleusercontent.com",
            ClientSecret = "secret-xyz",
        };

        calendar.ApplyGoogleOidcFallback(oidc);

        Assert.IsTrue(calendar.IsConfigured);
        Assert.AreEqual("12345.apps.googleusercontent.com", calendar.ClientId);
        Assert.AreEqual("secret-xyz", calendar.ClientSecret);
    }

    [TestMethod]
    public void ApplyGoogleOidcFallback_IgnoresNonGoogleOidcProvider()
    {
        var calendar = new GoogleCalendarOptions();
        var oidc = new OidcOptions
        {
            Enabled = true,
            Authority = "https://auth.example.com/application/o/coach/",
            ClientId = "authentik-client",
            ClientSecret = "authentik-secret",
        };

        calendar.ApplyGoogleOidcFallback(oidc);

        Assert.IsFalse(calendar.IsConfigured);
        Assert.AreEqual(string.Empty, calendar.ClientId);
        Assert.AreEqual(string.Empty, calendar.ClientSecret);
    }

    [TestMethod]
    public void ApplyGoogleOidcFallback_PreservesExplicitCalendarOverrides_AndNeverMixesPartial()
    {
        var explicitCalendar = new GoogleCalendarOptions
        {
            ClientId = "explicit-cal-id",
            ClientSecret = "explicit-cal-secret",
        };
        var googleOidc = new OidcOptions
        {
            Enabled = true,
            Authority = "https://accounts.google.com",
            ClientId = "oidc-id.apps.googleusercontent.com",
            ClientSecret = "oidc-secret",
        };

        explicitCalendar.ApplyGoogleOidcFallback(googleOidc);

        Assert.AreEqual("explicit-cal-id", explicitCalendar.ClientId);
        Assert.AreEqual("explicit-cal-secret", explicitCalendar.ClientSecret);

        var partialCalendar = new GoogleCalendarOptions { ClientId = "partial-only-id" };
        partialCalendar.ApplyGoogleOidcFallback(googleOidc);

        Assert.IsFalse(partialCalendar.IsConfigured);
        Assert.AreEqual("partial-only-id", partialCalendar.ClientId);
        Assert.AreEqual(string.Empty, partialCalendar.ClientSecret);
    }
}
