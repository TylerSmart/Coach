namespace App.Core.Scheduling;

public sealed class GoogleCalendarOptions
{
    public const string SectionName = "GoogleCalendar";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string PublicBaseUrl { get; set; } = string.Empty;

    public int SyncIntervalMinutes { get; set; } = 15;

    public bool AllowPrivateNetworkIcs { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}
