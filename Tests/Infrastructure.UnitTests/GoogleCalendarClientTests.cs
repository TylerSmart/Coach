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

    [TestMethod]
    public async Task UpsertCoachEventAsync_SerializesRemindersCorrectly()
    {
        var capturedBodies = new List<string>();
        using var handler = new SequenceHttpHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            capturedBodies.Add(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{ "id": "gevt-reminder-1" }""",
                    Encoding.UTF8,
                    "application/json"
                ),
            };
        });

        using var http = new HttpClient(handler);
        var client = new GoogleCalendarClient(http, Options.Create(new GoogleCalendarOptions()));
        var start = new DateTimeOffset(2026, 12, 23, 18, 0, 0, TimeSpan.Zero);
        var end = start.AddMinutes(30);

        await client.UpsertCoachEventAsync(
            "access-token",
            "coach-cal-1",
            new GoogleCalendarEventInput(
                null,
                "Custom 15m",
                "desc",
                start,
                end,
                GoogleCalendarEventReminder.Popup(15)
            )
        );
        await client.UpsertCoachEventAsync(
            "access-token",
            "coach-cal-1",
            new GoogleCalendarEventInput(
                "gevt-reminder-1",
                "At start",
                "desc",
                start,
                end,
                GoogleCalendarEventReminder.Popup(0)
            )
        );
        await client.UpsertCoachEventAsync(
            "access-token",
            "coach-cal-1",
            new GoogleCalendarEventInput(
                "gevt-reminder-1",
                "Disabled",
                "desc",
                start,
                end,
                GoogleCalendarEventReminder.Disabled
            )
        );
        await client.UpsertCoachEventAsync(
            "access-token",
            "coach-cal-1",
            new GoogleCalendarEventInput(
                "gevt-reminder-1",
                "Calendar default",
                "desc",
                start,
                end,
                GoogleCalendarEventReminder.CalendarDefault
            )
        );
        await client.UpsertCoachEventAsync(
            "access-token",
            "coach-cal-1",
            new GoogleCalendarEventInput("gevt-reminder-1", "Null fallback", "desc", start, end)
        );

        Assert.HasCount(5, capturedBodies);

        using (var doc = System.Text.Json.JsonDocument.Parse(capturedBodies[0]))
        {
            var reminders = doc.RootElement.GetProperty("reminders");
            Assert.IsFalse(reminders.GetProperty("useDefault").GetBoolean());
            var overrides = reminders.GetProperty("overrides");
            Assert.AreEqual(1, overrides.GetArrayLength());
            Assert.AreEqual("popup", overrides[0].GetProperty("method").GetString());
            Assert.AreEqual(15, overrides[0].GetProperty("minutes").GetInt32());
        }

        using (var doc = System.Text.Json.JsonDocument.Parse(capturedBodies[1]))
        {
            var reminders = doc.RootElement.GetProperty("reminders");
            Assert.IsFalse(reminders.GetProperty("useDefault").GetBoolean());
            var overrides = reminders.GetProperty("overrides");
            Assert.AreEqual(1, overrides.GetArrayLength());
            Assert.AreEqual("popup", overrides[0].GetProperty("method").GetString());
            Assert.AreEqual(0, overrides[0].GetProperty("minutes").GetInt32());
        }

        using (var doc = System.Text.Json.JsonDocument.Parse(capturedBodies[2]))
        {
            var reminders = doc.RootElement.GetProperty("reminders");
            Assert.IsFalse(reminders.GetProperty("useDefault").GetBoolean());
            var overrides = reminders.GetProperty("overrides");
            Assert.AreEqual(0, overrides.GetArrayLength());
        }

        foreach (var body in capturedBodies.Skip(3))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var reminders = doc.RootElement.GetProperty("reminders");
            Assert.IsTrue(reminders.GetProperty("useDefault").GetBoolean());
            Assert.IsFalse(reminders.TryGetProperty("overrides", out _));
        }
    }

    [TestMethod]
    public async Task ListEventsAsync_AnchorsAllDayEventsToUserTimeZoneMidnight_AcrossWestEastAndDst()
    {
        const string json = """
            {
              "items": [
                {
                  "id": "allday-trip",
                  "summary": "Holiday Trip",
                  "status": "confirmed",
                  "start": { "date": "2026-12-25" },
                  "end": { "date": "2027-01-01" }
                },
                {
                  "id": "allday-dst",
                  "summary": "Spring Forward Day",
                  "status": "confirmed",
                  "start": { "date": "2026-03-08" },
                  "end": { "date": "2026-03-09" }
                }
              ]
            }
            """;

        using var handler = new StubHttpHandler(json);
        using var http = new HttpClient(handler);
        var client = new GoogleCalendarClient(http, Options.Create(new GoogleCalendarOptions()));

        var denverTz = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
        var denverEvents = await client.ListEventsAsync(
            "access-token",
            "primary",
            new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 5, 0, 0, 0, TimeSpan.Zero),
            denverTz
        );

        Assert.HasCount(2, denverEvents);
        var denverTrip = denverEvents[0];
        Assert.IsTrue(denverTrip.IsAllDay);
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 25, 7, 0, 0, TimeSpan.Zero),
            denverTrip.StartUtc
        );
        Assert.AreEqual(new DateTimeOffset(2027, 1, 1, 7, 0, 0, TimeSpan.Zero), denverTrip.EndUtc);

        var denverDst = denverEvents[1];
        Assert.IsTrue(denverDst.IsAllDay);
        Assert.AreEqual(new DateTimeOffset(2026, 3, 8, 7, 0, 0, TimeSpan.Zero), denverDst.StartUtc);
        Assert.AreEqual(new DateTimeOffset(2026, 3, 9, 6, 0, 0, TimeSpan.Zero), denverDst.EndUtc);

        var tokyoTz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo");
        var tokyoEvents = await client.ListEventsAsync(
            "access-token",
            "primary",
            new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 5, 0, 0, 0, TimeSpan.Zero),
            tokyoTz
        );

        Assert.HasCount(2, tokyoEvents);
        var tokyoTrip = tokyoEvents[0];
        Assert.IsTrue(tokyoTrip.IsAllDay);
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero),
            tokyoTrip.StartUtc
        );
        Assert.AreEqual(
            new DateTimeOffset(2026, 12, 31, 15, 0, 0, TimeSpan.Zero),
            tokyoTrip.EndUtc
        );
    }

    [TestMethod]
    public async Task CreateSecondaryCalendarAndShare_UseConfiguredBaseUrlAndValidateInputs()
    {
        var captured = new List<(HttpMethod Method, string Url, string Body)>();
        using var handler = new SequenceHttpHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            captured.Add((req.Method, req.RequestUri!.ToString(), body));
            if (req.RequestUri.AbsolutePath.EndsWith("/calendars", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{ "id": "custom-cal-42", "summary": "Shared Running" }""",
                        Encoding.UTF8,
                        "application/json"
                    ),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{ "id": "acl-1" }""",
                    Encoding.UTF8,
                    "application/json"
                ),
            };
        });

        using var http = new HttpClient(handler);
        var opts = Options.Create(
            new GoogleCalendarOptions { CalendarApiBaseUrl = "http://127.0.0.1:9999/calendar/v3/" }
        );
        var client = new GoogleCalendarClient(http, opts);

        var created = await client.CreateSecondaryCalendarAsync(
            "tok",
            "Shared Running",
            "Shared coach plan",
            "America/Denver"
        );
        Assert.AreEqual("custom-cal-42", created.Id);
        Assert.AreEqual("Shared Running", created.Summary);
        Assert.IsFalse(created.IsPrimary);
        Assert.IsFalse(created.IsCoachCalendar);
        Assert.AreEqual("owner", created.AccessRole);

        await client.ShareCalendarWithUserAsync("tok", created.Id, "partner@example.com", "Writer");

        Assert.HasCount(2, captured);
        Assert.AreEqual("http://127.0.0.1:9999/calendar/v3/calendars", captured[0].Url);
        Assert.AreEqual(
            "http://127.0.0.1:9999/calendar/v3/calendars/custom-cal-42/acl?sendNotifications=true",
            captured[1].Url
        );
        using (var aclDoc = System.Text.Json.JsonDocument.Parse(captured[1].Body))
        {
            Assert.AreEqual("writer", aclDoc.RootElement.GetProperty("role").GetString());
            Assert.AreEqual(
                "user",
                aclDoc.RootElement.GetProperty("scope").GetProperty("type").GetString()
            );
            Assert.AreEqual(
                "partner@example.com",
                aclDoc.RootElement.GetProperty("scope").GetProperty("value").GetString()
            );
        }

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            client.ShareCalendarWithUserAsync("tok", "primary", "partner@example.com", "writer")
        );
        await Assert.ThrowsExactlyAsync<App.Core.Exceptions.DomainValidationException>(() =>
            client.ShareCalendarWithUserAsync(
                "tok",
                created.Id,
                "partner@example.com",
                "freeBusyReader"
            )
        );
        await Assert.ThrowsExactlyAsync<App.Core.Exceptions.DomainValidationException>(() =>
            client.CreateSecondaryCalendarAsync("tok", "primary", null, "UTC")
        );
    }
}
