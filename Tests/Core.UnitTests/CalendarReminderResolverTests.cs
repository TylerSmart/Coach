using App.Core.Scheduling;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class CalendarReminderResolverTests
{
    [TestMethod]
    public void ResolveForGoal_HandlesDefaultCustomZeroBoundsAndNone()
    {
        var def = CalendarReminderResolver.ResolveForGoal(CalendarReminderMode.Default, 15);
        Assert.IsTrue(def.UseDefault);
        Assert.IsNull(def.PopupMinutesBefore);

        var custom = CalendarReminderResolver.ResolveForGoal(CalendarReminderMode.Custom, 20);
        Assert.IsFalse(custom.UseDefault);
        Assert.AreEqual(20, custom.PopupMinutesBefore);

        var atStart = CalendarReminderResolver.ResolveForGoal(CalendarReminderMode.Custom, 0);
        Assert.IsFalse(atStart.UseDefault);
        Assert.AreEqual(0, atStart.PopupMinutesBefore);

        var clampedHigh = CalendarReminderResolver.ResolveForGoal(
            CalendarReminderMode.Custom,
            99999
        );
        Assert.AreEqual(40320, clampedHigh.PopupMinutesBefore);

        var clampedLow = CalendarReminderResolver.ResolveForGoal(CalendarReminderMode.Custom, -5);
        Assert.AreEqual(0, clampedLow.PopupMinutesBefore);

        var none = CalendarReminderResolver.ResolveForGoal(CalendarReminderMode.None, 15);
        Assert.IsFalse(none.UseDefault);
        Assert.IsNull(none.PopupMinutesBefore);

        var customMissingMinutes = CalendarReminderResolver.ResolveForGoal(
            CalendarReminderMode.Custom,
            null
        );
        Assert.IsTrue(customMissingMinutes.UseDefault);
    }

    [TestMethod]
    public void ResolveForHabit_InheritsFromGoalAndAllowsExplicitOverride()
    {
        // Standalone inheriting -> CalendarDefault
        var standalone = CalendarReminderResolver.ResolveForHabit(null, null, null, null);
        Assert.IsTrue(standalone.UseDefault);

        // Linked inheriting from Goal Custom / None / Default
        var inheritCustom = CalendarReminderResolver.ResolveForHabit(
            null,
            null,
            CalendarReminderMode.Custom,
            25
        );
        Assert.IsFalse(inheritCustom.UseDefault);
        Assert.AreEqual(25, inheritCustom.PopupMinutesBefore);

        var inheritNone = CalendarReminderResolver.ResolveForHabit(
            null,
            null,
            CalendarReminderMode.None,
            null
        );
        Assert.IsFalse(inheritNone.UseDefault);
        Assert.IsNull(inheritNone.PopupMinutesBefore);

        var inheritDefault = CalendarReminderResolver.ResolveForHabit(
            null,
            null,
            CalendarReminderMode.Default,
            null
        );
        Assert.IsTrue(inheritDefault.UseDefault);

        // Explicit habit overrides
        var overrideCustom = CalendarReminderResolver.ResolveForHabit(
            CalendarReminderMode.Custom,
            5,
            CalendarReminderMode.Custom,
            30
        );
        Assert.AreEqual(5, overrideCustom.PopupMinutesBefore);

        var overrideNone = CalendarReminderResolver.ResolveForHabit(
            CalendarReminderMode.None,
            null,
            CalendarReminderMode.Custom,
            30
        );
        Assert.IsFalse(overrideNone.UseDefault);
        Assert.IsNull(overrideNone.PopupMinutesBefore);

        var overrideDefault = CalendarReminderResolver.ResolveForHabit(
            CalendarReminderMode.Default,
            null,
            CalendarReminderMode.Custom,
            30
        );
        Assert.IsTrue(overrideDefault.UseDefault);
    }

    [TestMethod]
    public void ResolveForRoutineMembers_PicksEarliestCustomOrAllDisabledOrDefault()
    {
        Assert.IsTrue(CalendarReminderResolver.ResolveForRoutineMembers([]).UseDefault);

        var maxLead = CalendarReminderResolver.ResolveForRoutineMembers([
            (CalendarReminderMode.Custom, 10, null, null),
            (null, null, CalendarReminderMode.Custom, 30),
            (CalendarReminderMode.None, null, null, null),
        ]);
        Assert.IsFalse(maxLead.UseDefault);
        Assert.AreEqual(30, maxLead.PopupMinutesBefore);

        var atStartWinsOverNone = CalendarReminderResolver.ResolveForRoutineMembers([
            (CalendarReminderMode.Custom, 0, null, null),
            (CalendarReminderMode.None, null, null, null),
        ]);
        Assert.IsFalse(atStartWinsOverNone.UseDefault);
        Assert.AreEqual(0, atStartWinsOverNone.PopupMinutesBefore);

        var allDisabled = CalendarReminderResolver.ResolveForRoutineMembers([
            (CalendarReminderMode.None, null, null, null),
            (null, null, CalendarReminderMode.None, null),
        ]);
        Assert.IsFalse(allDisabled.UseDefault);
        Assert.IsNull(allDisabled.PopupMinutesBefore);

        var mixedDefaultAndNone = CalendarReminderResolver.ResolveForRoutineMembers([
            (CalendarReminderMode.None, null, null, null),
            (CalendarReminderMode.Default, null, null, null),
        ]);
        Assert.IsTrue(mixedDefaultAndNone.UseDefault);
    }
}
