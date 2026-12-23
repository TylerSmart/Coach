using System.Net;
using System.Text;
using App.Core.Scheduling;
using App.Infrastructure.Scheduling;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Infrastructure.UnitTests;

[TestClass]
public sealed class GoogleCalendarClientTests
{
    private sealed class StubHttpHandler(string responseJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
                }
            );
    }

    [TestMethod]
    public async Task ListCalendarsAsync_PrefersSummaryOverride_OverSummary_AndFallsBackToId()
    {
        const string json = """
            {
              "items": [
                {
                  "id": "work-outlook-ics@group.calendar.google.com",
                  "summary": "Calendar",
                  "summaryOverride": "  Work Outlook  ",
                  "primary": false,
                  "accessRole": "reader"
                },
                {
                  "id": "primary",
                  "summary": "Personal",
                  "summaryOverride": null,
                  "primary": true,
                  "accessRole": "owner"
                },
                {
                  "id": "blank-cal@group.calendar.google.com",
                  "summary": "   ",
                  "summaryOverride": "  ",
                  "primary": false,
                  "accessRole": "reader"
                }
              ]
            }
            """;

        using var handler = new StubHttpHandler(json);
        using var http = new HttpClient(handler);
        var client = new GoogleCalendarClient(http, Options.Create(new GoogleCalendarOptions()));

        var calendars = await client.ListCalendarsAsync("access-token");

        Assert.HasCount(3, calendars);
        Assert.AreEqual("Work Outlook", calendars[0].Summary);
        Assert.AreEqual("Personal", calendars[1].Summary);
        Assert.IsTrue(calendars[1].IsPrimary);
        Assert.AreEqual("blank-cal@group.calendar.google.com", calendars[2].Summary);
    }

    private sealed class SequenceHttpHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder
    ) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(responder(request));
    }

    [TestMethod]
    public async Task GetCoachEventAsync_ReturnsEventForActive_AndNullForCancelled404Or410()
    {
        var callCount = 0;
        using var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return callCount switch
            {
                1 => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """
                        {
                          "id": "evt-active",
                          "summary": "Moved Walk",
                          "status": "confirmed",
                          "start": { "dateTime": "2026-12-23T18:00:00Z" },
                          "end": { "dateTime": "2026-12-23T18:30:00Z" }
                        }
                        """,
                        Encoding.UTF8,
                        "application/json"
                    ),
                },
                2 => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """
                        {
                          "id": "evt-cancelled",
                          "summary": "Cancelled Walk",
                          "status": "cancelled",
                          "start": { "dateTime": "2026-12-23T18:00:00Z" },
                          "end": { "dateTime": "2026-12-23T18:30:00Z" }
                        }
                        """,
                        Encoding.UTF8,
                        "application/json"
                    ),
                },
                3 => new HttpResponseMessage(HttpStatusCode.NotFound),
                _ => new HttpResponseMessage(HttpStatusCode.Gone),
            };
        });

        using var http = new HttpClient(handler);
        var client = new GoogleCalendarClient(http, Options.Create(new GoogleCalendarOptions()));

        var active = await client.GetCoachEventAsync("access-token", "coach-cal-1", "evt-active");
        Assert.IsNotNull(active);
        Assert.AreEqual("evt-active", active.ExternalEventId);
        Assert.AreEqual("Moved Walk", active.Summary);
        Assert.AreEqual(new DateTimeOffset(2026, 12, 23, 18, 0, 0, TimeSpan.Zero), active.StartUtc);
        Assert.AreEqual(new DateTimeOffset(2026, 12, 23, 18, 30, 0, TimeSpan.Zero), active.EndUtc);

        var cancelled = await client.GetCoachEventAsync(
            "access-token",
            "coach-cal-1",
            "evt-cancelled"
        );
        Assert.IsNull(cancelled);

        var notFound = await client.GetCoachEventAsync(
            "access-token",
            "coach-cal-1",
            "evt-missing"
        );
        Assert.IsNull(notFound);

        var gone = await client.GetCoachEventAsync("access-token", "coach-cal-1", "evt-gone");
        Assert.IsNull(gone);
    }
}
