using App.Core.Scheduling;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class IcsFeedParserTests
{
    [TestMethod]
    public void ParseEvents_HandlesFoldedLinesAllDayTransparentCancelledAndDailyRrule()
    {
        const string ics = """
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            UID:evt-1
            SUMMARY:Team Architecture
              Sync\, Weekly
            DTSTART:20261222T160000Z
            DTEND:20261222T170000Z
            END:VEVENT
            BEGIN:VEVENT
            UID:evt-free
            SUMMARY:Optional Lunch
            DTSTART:20261222T190000Z
            DURATION:PT45M
            TRANSP:TRANSPARENT
            END:VEVENT
            BEGIN:VEVENT
            UID:evt-cancelled
            SUMMARY:Cancelled Call
            STATUS:CANCELLED
            DTSTART:20261222T180000Z
            DTEND:20261222T183000Z
            END:VEVENT
            BEGIN:VEVENT
            UID:evt-standup
            SUMMARY:Daily Standup
            DTSTART:20261221T150000Z
            DTEND:20261221T151500Z
            RRULE:FREQ=DAILY;COUNT=3
            END:VEVENT
            BEGIN:VEVENT
            UID:evt-allday
            SUMMARY:Company Holiday
            DTSTART;VALUE=DATE:20261225
            END:VEVENT
            END:VCALENDAR
            """;

        var start = new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        var events = IcsFeedParser.ParseEvents(ics, start, end, TimeZoneInfo.Utc);

        Assert.IsTrue(
            events.Any(e =>
                e.ExternalEventId == "evt-1" && e.Summary == "Team Architecture Sync, Weekly"
            )
        );
        Assert.IsTrue(
            events.Any(e =>
                e.ExternalEventId == "evt-free" && e.BusyState == ExternalEventBusyState.Free
            )
        );
        Assert.IsFalse(events.Any(e => e.ExternalEventId == "evt-cancelled"));

        var standups = events.Where(e => e.Summary == "Daily Standup").ToList();
        Assert.HasCount(2, standups); // Dec 22 and Dec 23 inside [Dec 22..26), Dec 21 excluded

        var allDay = events.FirstOrDefault(e => e.ExternalEventId == "evt-allday");
        Assert.IsNotNull(allDay);
        Assert.IsTrue(allDay.IsAllDay);
    }

    [TestMethod]
    public void ParseEvents_ExpandsWeeklyByDayRruleWithinWindow()
    {
        const string ics = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:evt-mwf
            SUMMARY:Deep Review
            DTSTART:20261221T170000Z
            DTEND:20261221T180000Z
            RRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR
            END:VEVENT
            END:VCALENDAR
            """;

        var start = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);

        var events = IcsFeedParser.ParseEvents(ics, start, end, TimeZoneInfo.Utc);
        Assert.HasCount(3, events); // Mon 21, Wed 23, Fri 25
    }
}
