using App.Core.Coach;

namespace App.API.Http;

public sealed class HttpContextClientTimeZoneAccessor(IHttpContextAccessor httpContextAccessor)
    : IClientTimeZoneAccessor
{
    public const string HeaderName = "X-Coach-TimeZone";

    public string? GetClientTimeZoneId()
    {
        var raw = httpContextAccessor.HttpContext?.Request.Headers[HeaderName].FirstOrDefault();
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }
}
