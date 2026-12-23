using System.Net;
using App.Core.Exceptions;
using App.Core.Scheduling;
using Microsoft.Extensions.Options;

namespace App.Infrastructure.Scheduling;

public sealed class IcsFeedClient(HttpClient httpClient, IOptions<GoogleCalendarOptions> options)
    : IIcsFeedClient
{
    private const int MaxRedirects = 3;
    private const int MaxFeedBytes = 5 * 1024 * 1024;

    public async Task<string> FetchIcsAsync(
        string feedUrl,
        CancellationToken cancellationToken = default
    )
    {
        var currentUri = await CalendarUrlValidator.ValidateAndResolveAsync(
            feedUrl,
            options.Value.AllowPrivateNetworkIcs,
            cancellationToken
        );

        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
            req.Headers.TryAddWithoutValidation("Accept", "text/calendar, text/plain;q=0.8");
            req.Headers.TryAddWithoutValidation("User-Agent", "CoachCalendarSync/1.0");

            using var resp = await httpClient.SendAsync(
                req,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken
            );

            if (
                resp.StatusCode
                is HttpStatusCode.MovedPermanently
                    or HttpStatusCode.Found
                    or HttpStatusCode.TemporaryRedirect
                    or HttpStatusCode.PermanentRedirect
            )
            {
                if (hop == MaxRedirects || resp.Headers.Location is null)
                {
                    throw new DomainValidationException(
                        "Calendar feed exceeded maximum HTTP redirects.",
                        "ICS redirect limit"
                    );
                }

                var nextUri = resp.Headers.Location.IsAbsoluteUri
                    ? resp.Headers.Location
                    : new Uri(currentUri, resp.Headers.Location);
                currentUri = await CalendarUrlValidator.ValidateAndResolveAsync(
                    nextUri.ToString(),
                    options.Value.AllowPrivateNetworkIcs,
                    cancellationToken
                );
                continue;
            }

            if (!resp.IsSuccessStatusCode)
            {
                throw new DomainValidationException(
                    $"Calendar feed returned HTTP {(int)resp.StatusCode}.",
                    "ICS download failed"
                );
            }

            if (resp.Content.Headers.ContentLength > MaxFeedBytes)
            {
                throw new DomainValidationException(
                    "Calendar feed exceeds 5 MB maximum size.",
                    "ICS feed too large"
                );
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                totalRead += read;
                if (totalRead > MaxFeedBytes)
                {
                    throw new DomainValidationException(
                        "Calendar feed exceeds 5 MB maximum size.",
                        "ICS feed too large"
                    );
                }
                buffer.Write(chunk, 0, read);
            }

            return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
        }

        throw new DomainValidationException(
            "Unable to download calendar feed.",
            "ICS download failed"
        );
    }
}
