using App.Core.Authentication;

namespace App.Core.Scheduling;

public sealed class GoogleCalendarOptions
{
    public const string SectionName = "GoogleCalendar";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string PublicBaseUrl { get; set; } = string.Empty;

    public int SyncIntervalMinutes { get; set; } = 15;

    public bool AllowPrivateNetworkIcs { get; set; }

    public string TokenEndpoint { get; set; } = "https://oauth2.googleapis.com/token";

    public string CalendarApiBaseUrl { get; set; } = "https://www.googleapis.com/calendar/v3";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public static bool IsGoogleOidcConfig(OidcOptions? oidc)
    {
        if (
            oidc is null
            || string.IsNullOrWhiteSpace(oidc.ClientId)
            || string.IsNullOrWhiteSpace(oidc.ClientSecret)
        )
        {
            return false;
        }

        if (
            oidc
                .ClientId.Trim()
                .EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        return IsGoogleAccountsHost(oidc.Authority)
            || IsGoogleAccountsHost(oidc.AuthorizationEndpoint);
    }

    public void ApplyGoogleOidcFallback(OidcOptions? oidc)
    {
        if (!string.IsNullOrWhiteSpace(ClientId) || !string.IsNullOrWhiteSpace(ClientSecret))
        {
            return;
        }

        if (!IsGoogleOidcConfig(oidc))
        {
            return;
        }

        ClientId = oidc!.ClientId.Trim();
        ClientSecret = oidc.ClientSecret!.Trim();
    }

    private static bool IsGoogleAccountsHost(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && string.Equals(uri.Host, "accounts.google.com", StringComparison.OrdinalIgnoreCase);
}
