using System.Linq;
using System.Text.Json.Nodes;
using Remindly.Core;
using Remindly.Core.Sync;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>
/// 2.45 (round 8 part 3, approved 19 December 2026): the Today's Pending alarm. It rings at a regular gap while tasks
/// are pending, between 08:00 and 22:00, for every pending task; tasks still pending carry over and the alarm starts
/// again the next day; one setting for the phone and the PC.
/// </summary>
public class PendingAlarmTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static long At(int day, int hour, int minute = 0) => new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static readonly long Now = At(19, 11, 7);
    private const long Minute = 60_000L, Day = 86_400_000L;
    private static readonly PendingAlarmSettings Default = new();
    private static readonly TaskList Pending = new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName, CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList Home = new() { Id = 77, Name = "Home", CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList[] Lists = { Pending, Home };
    private static Item Task(long id, long? due = null, long? pendingAt = null, bool done = false, bool inPending = true) => new()
    {
        Id = id, Tab = Tab.TASKS, Title = "Task " + id, ListId = Home.Id, Group = "Home", InPending = inPending,
        PendingAt = pendingAt ?? Now - 3_600_000, CreatedAt = Now - 5 * Day, DueAt = due, Done = done, DoneAt = done ? Now - 1000 : null,
    };

    [Fact]
    public void The_strip_is_stale_once_its_next_ring_has_passed()
    {
        long shown = PendingAlarm.NextSlot(Default, Now)!.Value;                       // 11:30, shown at 11:07
        Assert.Equal(At(19, 11, 30), shown);
        Assert.False(PendingAlarm.StripStale(shown, PendingAlarm.NextSlot(Default, At(19, 11, 29))));
        Assert.True(PendingAlarm.StripStale(shown, PendingAlarm.NextSlot(Default, At(19, 11, 30))));    // now 12:00 is next
        Assert.Equal("12:00 today", PendingAlarm.NextText(Default, At(19, 11, 30), Utc));
        Assert.True(PendingAlarm.StripStale(shown, PendingAlarm.NextSlot(Default with { On = false }, Now)));
        Assert.True(PendingAlarm.StripStale(null, shown));                             // the first tick writes it once
    }

    [Fact]
    public void Ring_times_are_clock_times_also_on_a_day_the_clocks_change()
    {
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        long Local(int month, int day, int hour) => Clock.FromLocal(new DateTime(2027, month, day, hour, 0, 0), newYork);
        int ClockOf(long ms) => (int)Clock.ToLocal(ms, newYork).TimeOfDay.TotalMinutes;
        var twentyHours = Default with { GapMin = 1200 };                  // one ring a day, at 08:00
        // 14 March 2027: the clocks go forward (a 23-hour day). 7 November 2027: back (a 25-hour day).
        foreach (var (month, day) in new[] { (3, 14), (11, 7) })
        {
            long noon = Local(month, day, 12);
            Assert.Equal(new[] { 480 }, PendingAlarm.Slots(twentyHours, noon, newYork).Select(ClockOf));
            Assert.Equal(Local(month, day, 8), PendingAlarm.DueSlot(twentyHours, noon, 0, newYork));
            var slots = PendingAlarm.Slots(Default, noon, newYork).Select(ClockOf).ToList();
            Assert.Equal(480, slots.First());
            Assert.Equal(1320, slots.Last());
            Assert.Equal(29, slots.Count);                                 // 08:00 to 22:00 every 30 minutes
            Assert.Equal(Local(month, day, 8), PendingAlarm.NextSlot(Default, Local(month, day - 1, 23), newYork));
        }
    }

    [Fact]
    public void The_defaults_are_the_approved_ones()
    {
        Assert.True(Default.On);
        Assert.Equal(30, Default.GapMin);
        Assert.Equal((480, 1320), (Default.FromMin, Default.ToMin));              // 08:00 to 22:00
        Assert.Equal(PendingAlarm.Carry, Default.NextDay);
        Assert.Equal(PendingAlarm.All, Default.RingFor);
        Assert.True(Default.Popup && Default.Sound);
        Assert.Equal(new[] { 15, 30, 45, 60, 120, 180, 240, 300, 360, 480, 600, 720, 960, 1200 }, PendingAlarm.Gaps);
        Assert.Equal(new[] { "15 min", "45 min", "1 h", "20 h" }, new[] { 15, 45, 60, 1200 }.Select(PendingAlarm.GapLabel));
    }

    [Fact]
    public void The_rings_sit_on_fixed_times_from_the_start_of_the_hours()
    {
        var slots = PendingAlarm.Slots(Default, Now, Utc);
        Assert.Equal(At(19, 8), slots.First());
        Assert.Equal(At(19, 22), slots.Last());
        Assert.Equal(29, slots.Count);                                              // 08:00, 08:30 … 22:00
        Assert.Equal(new[] { At(19, 8), At(19, 20) }, PendingAlarm.Slots(Default with { GapMin = 720 }, Now, Utc));
        Assert.Equal(new[] { At(19, 8) }, PendingAlarm.Slots(Default with { GapMin = 1200 }, Now, Utc));   // 20 h: once a day
    }

    [Fact]
    public void A_ring_is_due_once_for_the_latest_time_inside_the_hours()
    {
        Assert.Equal(At(19, 11), PendingAlarm.DueSlot(Default, Now, 0, Utc));                  // 11:07 → the 11:00 ring
        Assert.Null(PendingAlarm.DueSlot(Default, Now, At(19, 11), Utc));                      // it rang already
        Assert.Equal(At(19, 11, 30), PendingAlarm.DueSlot(Default, At(19, 11, 30), At(19, 11), Utc));
        // After a long sleep only the latest time rings, once.
        Assert.Equal(At(19, 15), PendingAlarm.DueSlot(Default, At(19, 15, 20), At(19, 9), Utc));
        Assert.Null(PendingAlarm.DueSlot(Default, At(19, 7, 59), 0, Utc));                     // before the hours
        Assert.Null(PendingAlarm.DueSlot(Default, At(19, 22, 1), 0, Utc));                     // after the hours
        Assert.Equal(At(19, 22), PendingAlarm.DueSlot(Default, At(19, 22), 0, Utc));
        Assert.Null(PendingAlarm.DueSlot(Default with { On = false }, Now, 0, Utc));
    }

    [Fact]
    public void Stop_for_today_is_quiet_today_and_starts_again_tomorrow()
    {
        var stopped = PendingAlarm.Stop(Default, Now, Utc);
        Assert.Equal("2026-12-19", stopped.StoppedDay);
        Assert.True(stopped.UpdatedAt >= Now);
        Assert.True(PendingAlarm.Stopped(stopped, Now, Utc));
        Assert.Null(PendingAlarm.DueSlot(stopped, At(19, 15), 0, Utc));
        Assert.Equal(At(20, 8), PendingAlarm.NextSlot(stopped, Now, Utc));
        Assert.Equal(At(20, 8), PendingAlarm.DueSlot(stopped, At(20, 8, 1), At(19, 11), Utc)); // the next day it rings again
        Assert.False(PendingAlarm.Stopped(stopped, At(20, 9), Utc));
        var resumed = PendingAlarm.Resume(stopped, Now + 5);
        Assert.Null(resumed.StoppedDay);
        Assert.True(resumed.UpdatedAt > stopped.UpdatedAt);
        Assert.Equal("Alarm stopped for today. It starts again tomorrow at 08:00 if tasks are still pending.", PendingAlarm.StoppedMessage(Default));
    }

    [Fact]
    public void The_next_ring_and_the_words_on_the_strip()
    {
        Assert.Equal(At(19, 11, 30), PendingAlarm.NextSlot(Default, Now, Utc));
        Assert.Equal("11:30 today", PendingAlarm.NextText(Default, Now, Utc));
        Assert.Equal("08:00 tomorrow, because the next ring would fall after 22:00", PendingAlarm.NextText(Default, At(19, 22, 5), Utc));
        Assert.Equal("08:00 today", PendingAlarm.NextText(Default, At(19, 6), Utc));
        Assert.Equal("never, the alarm is off", PendingAlarm.NextText(Default with { On = false }, Now, Utc));
        Assert.Equal("08:00 tomorrow", PendingAlarm.NextText(PendingAlarm.Stop(Default, Now, Utc), Now, Utc));
        Assert.Equal("08:00 tomorrow, because the next ring would fall after 22:00", PendingAlarm.NextText(Default with { GapMin = 1200 }, Now, Utc));
        Assert.Equal("Alarm every 30 min", PendingAlarm.Head(Default, Now, Utc));
        Assert.Equal("Alarm every 2 h", PendingAlarm.Head(Default with { GapMin = 120 }, Now, Utc));
        Assert.Equal("Alarm is off", PendingAlarm.Head(Default with { On = false }, Now, Utc));
        Assert.Equal("Alarm paused for today", PendingAlarm.Head(PendingAlarm.Stop(Default, Now, Utc), Now, Utc));
        Assert.Equal("Next ring: 11:30 today · rings between 08:00 and 22:00 while tasks are pending", PendingAlarm.Sub(Default, Now, Utc));
        Assert.Equal("Turn it on in Settings › Alerts.", PendingAlarm.Sub(Default with { On = false }, Now, Utc));
        Assert.Equal("Today's Pending · 3 tasks still pending", PendingAlarm.Title(3));
        Assert.Equal("Today's Pending · 1 task still pending", PendingAlarm.Title(1));
        Assert.Equal("11:00 · every 30 min", PendingAlarm.Tag(Default, At(19, 11), Utc));
        Assert.Equal("Next ring: 11:30 today. Tasks still pending at 22:00 stay in the list and the alarm starts again tomorrow at 08:00.",
            PendingAlarm.Note(Default, Now, Utc));
    }

    [Fact]
    public void It_rings_for_every_pending_task_and_carried_over_tasks_ring_again()
    {
        var items = new[]
        {
            Task(1), Task(2, pendingAt: Now - 2 * Day),          // carried over from an earlier day
            Task(3, done: true), Task(4, inPending: false),      // done, and not in Today's Pending
            Task(5, due: Now + 3 * Day),                         // due on a later day
            Task(6) with { DeletedAt = Now },
        };
        Assert.Equal(new long[] { 1, 2, 5 }, PendingAlarm.Ringing(items, Lists, Default, Now, zone: Utc).Select(i => i.Id));
        // Option B of decision 1: carried-over tasks stay in the list but do not ring.
        Assert.Equal(new long[] { 1, 5 }, PendingAlarm.Ringing(items, Lists, Default with { NextDay = PendingAlarm.Quiet }, Now, zone: Utc).Select(i => i.Id));
        // Option B of decision 2: only tasks due today or earlier.
        var dated = new[] { Task(1), Task(7, due: Now - Day), Task(8, due: At(19, 23)), Task(5, due: Now + 3 * Day) };
        Assert.Equal(new long[] { 7, 8 }, PendingAlarm.Ringing(dated, Lists, Default with { RingFor = PendingAlarm.Due }, Now, zone: Utc).Select(i => i.Id));
        Assert.Empty(PendingAlarm.Ringing(new[] { Task(3, done: true) }, Lists, Default, Now, zone: Utc));
    }

    [Fact]
    public void A_broken_copy_is_healed_to_something_every_rule_can_use()
    {
        var healed = PendingAlarm.Heal(new PendingAlarmSettings { GapMin = 0, FromMin = 900, ToMin = 300, NextDay = "x", RingFor = null!, StoppedDay = "yesterday", UpdatedAt = -5 });
        Assert.Equal(30, healed.GapMin);
        Assert.Equal((480, 1320), (healed.FromMin, healed.ToMin));
        Assert.Equal((PendingAlarm.Carry, PendingAlarm.All), (healed.NextDay, healed.RingFor));
        Assert.Null(healed.StoppedDay);
        Assert.Equal(0, healed.UpdatedAt);
        Assert.Equal(120, PendingAlarm.Heal(new PendingAlarmSettings { GapMin = 100 }).GapMin);   // the nearest of the fourteen
        Assert.Equal(1200, PendingAlarm.Heal(new PendingAlarmSettings { GapMin = 5000 }).GapMin);
        Assert.True(PendingAlarm.Heal(null).On);
        Assert.Equal(480, PendingAlarm.ParseTime("08:00"));
        Assert.Equal(1320, PendingAlarm.ParseTime(" 22.00 "));
        Assert.Null(PendingAlarm.ParseTime("25:00"));
        Assert.Null(PendingAlarm.ParseTime("eight"));
        Assert.Equal("07:05", PendingAlarm.TimeText(425));
    }

    [Fact]
    public void One_setting_for_the_phone_and_the_PC_the_newer_copy_wins()
    {
        var mine = Default with { GapMin = 60, UpdatedAt = 100 };
        var theirs = Default with { GapMin = 15, UpdatedAt = 200 };
        Assert.Equal(15, PendingAlarm.Newer(mine, theirs).GapMin);
        Assert.Equal(60, PendingAlarm.Newer(mine, theirs with { UpdatedAt = 50 }).GapMin);
        Assert.Equal(60, PendingAlarm.Newer(mine, theirs with { UpdatedAt = 100 }).GapMin);     // an equal pair keeps mine
        Assert.Equal(60, PendingAlarm.Newer(mine, null).GapMin);
        Assert.Equal(15, PendingAlarm.Newer(null, theirs).GapMin);
        var changed = PendingAlarm.Changed(mine with { GapMin = 120 }, mine, 90);               // the clock is behind the last change
        Assert.Equal(101, changed.UpdatedAt);
        Assert.Equal(500, PendingAlarm.Changed(mine, mine, 500).UpdatedAt);
    }

    [Fact]
    public void The_PC_sends_its_newer_copy_and_takes_the_phones_newer_copy()
    {
        var local = new RemindlyData { Settings = new AppSettings { PendingAlarm = Default with { GapMin = 60, UpdatedAt = 300 }, PendingAlarmLastRung = 77 } };
        var remote = new CloudDocument("app", """{"settingsUpdatedAt":50,"taskLists":[],"shopLists":[],"phoneOnlyFlag":true,"pendingAlarm":{"on":true,"gapMin":15,"fromMin":480,"toMin":1320,"updatedAt":200}}""", 50, 71);
        var plan = CloudListSettings.Reconcile(remote, local.Settings, 400);
        var uploaded = JsonNode.Parse(plan.Upload!.Json)!;
        Assert.Equal(60, uploaded["pendingAlarm"]!["gapMin"]!.GetValue<int>());
        Assert.Equal(300, uploaded["pendingAlarm"]!["updatedAt"]!.GetValue<long>());
        Assert.True(uploaded["phoneOnlyFlag"]!.GetValue<bool>());                               // the phone's own keys stay
        Assert.Null(uploaded["pendingAlarmLastRung"]);                                          // kept on this PC
        DataStore.MergeInto(local, new RemindlyData { Settings = plan.Incoming }, 400);
        Assert.Equal(60, local.Settings.PendingAlarm.GapMin);                                   // the PC's copy was newer

        // The phone changed it later: nothing to upload, and the PC takes it.
        var newer = new CloudDocument("app", """{"settingsUpdatedAt":900,"taskLists":[],"shopLists":[],"pendingAlarm":{"on":false,"gapMin":120,"fromMin":540,"toMin":1260,"nextDay":"QUIET","ringFor":"DUE","popup":false,"sound":false,"stoppedDay":"2026-12-19","updatedAt":800}}""", 900, 71);
        var second = CloudListSettings.Reconcile(newer, local.Settings, 1000);
        Assert.Null(second.Upload);
        DataStore.MergeInto(local, new RemindlyData { Settings = second.Incoming }, 1000);
        var alarm = local.Settings.PendingAlarm;
        Assert.False(alarm.On);
        Assert.Equal((120, 540, 1260), (alarm.GapMin, alarm.FromMin, alarm.ToMin));
        Assert.Equal((PendingAlarm.Quiet, PendingAlarm.Due, false, false, "2026-12-19"), (alarm.NextDay, alarm.RingFor, alarm.Popup, alarm.Sound, alarm.StoppedDay));
        Assert.Equal(77, local.Settings.PendingAlarmLastRung);

        // A phone that has no alarm record yet (older than 2.45) changes nothing here and gets nothing until the PC changes the alarm.
        var old = new CloudDocument("app", """{"settingsUpdatedAt":950,"taskLists":[],"shopLists":[]}""", 950, 71);
        var fresh = new RemindlyData { Settings = new AppSettings() };
        Assert.Null(CloudListSettings.Reconcile(old, fresh.Settings, 1000).Upload);
        Assert.NotNull(CloudListSettings.Reconcile(old, local.Settings, 1000).Upload);
    }

    [Fact]
    public void A_malformed_copy_in_the_cloud_never_stops_the_sync()
    {
        var local = new AppSettings();
        var bad = new CloudDocument("app", """{"settingsUpdatedAt":50,"taskLists":[],"shopLists":[],"pendingAlarm":"oops"}""", 50, 71);
        var plan = CloudListSettings.Reconcile(bad, local, 400);
        Assert.Null(plan.Upload);
        Assert.True(plan.Incoming.PendingAlarm.On);
    }

    [Fact]
    public void The_record_keeps_its_field_names_on_the_wire()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Default with { StoppedDay = "2026-12-19", UpdatedAt = 5 }, Json.Options).Replace(" ", "");
        foreach (var name in new[] { "\"on\":true", "\"gapMin\":30", "\"fromMin\":480", "\"toMin\":1320", "\"nextDay\":\"CARRY\"", "\"ringFor\":\"ALL\"",
                     "\"popup\":true", "\"sound\":true", "\"stoppedDay\":\"2026-12-19\"", "\"updatedAt\":5" })
            Assert.Contains(name, json);
        var settings = System.Text.Json.JsonSerializer.Serialize(new AppSettings(), Json.Options);
        Assert.Contains("\"pendingAlarm\"", settings);
    }
}
