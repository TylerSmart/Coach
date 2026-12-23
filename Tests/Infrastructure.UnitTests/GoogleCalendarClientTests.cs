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
}
