using System.Globalization;

namespace Remindly.Core;

/// <summary>
/// The Today's Pending alarm as it is stored and synced (2.44, round 8 part 3). One record for the phone and the PC:
/// it rides the settings document under "pendingAlarm" and the newer copy wins, so a change on one device reaches
/// the other. Field names are the same in Android's PendingAlarm.
/// </summary>
public sealed record PendingAlarmSettings
{
    /// <summary>Ring while Today's Pending has pending tasks.</summary>
    public bool On { get; init; } = true;
    /// <summary>Minutes between rings: one of <see cref="PendingAlarm.Gaps"/>.</summary>
    public int GapMin { get; init; } = 30;
    /// <summary>Ring between these two times of the day, as minutes after midnight (08:00 and 22:00).</summary>
    public int FromMin { get; init; } = 480;
    public int ToMin { get; init; } = 1320;
    /// <summary>Tasks still pending when the day ends: "CARRY" rings for them again the next day, "QUIET" does not.</summary>
    public string NextDay { get; init; } = PendingAlarm.Carry;
    /// <summary>"ALL": every pending task. "DUE": only tasks due today or earlier.</summary>
    public string RingFor { get; init; } = PendingAlarm.All;
    public bool Popup { get; init; } = true;
    public bool Sound { get; init; } = true;
    /// <summary>"Stop for today": the day ("2026-12-19") the alarm was stopped for. It starts again the next day.</summary>
    public string? StoppedDay { get; init; }
    public long UpdatedAt { get; init; }
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; init; }
}

/// <summary>
/// When the Today's Pending alarm rings and what it says. The rings sit on fixed times of the day: the first at the
/// start of the ring hours, then one every gap until the hours end. Fixed times make the phone and the PC ring at the
/// same moments without talking to each other, and a device needs to remember only the last time it rang.
/// </summary>
public static class PendingAlarm
{
    public const string Carry = "CARRY", Quiet = "QUIET";
    public const string All = "ALL", Due = "DUE";

    /// <summary>The fourteen gaps Krishna asked for: 15, 30, 45 minutes and 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20 hours.</summary>
    public static readonly int[] Gaps = { 15, 30, 45, 60, 120, 180, 240, 300, 360, 480, 600, 720, 960, 1200 };

    public static string GapLabel(int minutes) => minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h";

    public static string NormalizeNextDay(string? code) =>
        string.Equals(code?.Trim(), Quiet, StringComparison.OrdinalIgnoreCase) ? Quiet : Carry;

    public static string NormalizeRingFor(string? code) =>
        string.Equals(code?.Trim(), Due, StringComparison.OrdinalIgnoreCase) ? Due : All;

    /// <summary>A record every rule can trust: a known gap, hours that make a day, known codes.</summary>
    public static PendingAlarmSettings Heal(PendingAlarmSettings? s)
    {
        s ??= new PendingAlarmSettings();
        int gap = Gaps.Contains(s.GapMin) ? s.GapMin : Gaps.OrderBy(g => Math.Abs(g - s.GapMin)).First();
        if (s.GapMin <= 0) gap = 30;
        int from = Math.Clamp(s.FromMin, 0, 1439), to = Math.Clamp(s.ToMin, 0, 1439);
        if (to <= from) { from = 480; to = 1320; }
        string? stopped = DateTime.TryParseExact(s.StoppedDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? s.StoppedDay : null;
        return s with
        {
            GapMin = gap, FromMin = from, ToMin = to, NextDay = NormalizeNextDay(s.NextDay), RingFor = NormalizeRingFor(s.RingFor),
            StoppedDay = stopped, UpdatedAt = Math.Max(0, s.UpdatedAt),
        };
    }

    /// <summary>The newer of two copies (the phone's and the PC's). An equal pair keeps <paramref name="mine"/>.</summary>
    public static PendingAlarmSettings Newer(PendingAlarmSettings? mine, PendingAlarmSettings? theirs)
    {
        if (theirs == null) return Heal(mine);
        if (mine == null) return Heal(theirs);
        return Heal(theirs.UpdatedAt > mine.UpdatedAt ? theirs : mine);
    }

    /// <summary>A change made now: stamped newer than the copy it replaces, so it wins on the other device.</summary>
    public static PendingAlarmSettings Changed(PendingAlarmSettings changed, PendingAlarmSettings? before, long now) =>
        Heal(changed) with { UpdatedAt = Math.Max(now, (before?.UpdatedAt ?? 0) == long.MaxValue ? long.MaxValue : (before?.UpdatedAt ?? 0) + 1) };

    public static string DayKey(long now, TimeZoneInfo? zone = null) =>
        Clock.LocalDate(now, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>True on the day "Stop for today" (or "Pause for today") was chosen.</summary>
    public static bool Stopped(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null) => s.StoppedDay == DayKey(now, zone);

    public static PendingAlarmSettings Stop(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null) =>
        Changed(s with { StoppedDay = DayKey(now, zone) }, s, now);

    public static PendingAlarmSettings Resume(PendingAlarmSettings s, long now) => Changed(s with { StoppedDay = null }, s, now);

    private static long At(long now, int minuteOfDay, TimeZoneInfo? zone, int addDays = 0) =>
        Clock.FromLocal(Clock.LocalDate(now, zone).AddDays(addDays).AddMinutes(minuteOfDay), zone);

    private static int MinuteOfDay(long ms, TimeZoneInfo? zone) => (int)Clock.ToLocal(ms, zone).TimeOfDay.TotalMinutes;

    /// <summary>Today's ring times: the start of the ring hours, then every gap, up to the end of the hours.</summary>
    public static List<long> Slots(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        var slots = new List<long>();
        for (int minute = s.FromMin; minute <= s.ToMin; minute += s.GapMin) slots.Add(At(now, minute, zone));
        return slots;
    }

    /// <summary>
    /// The ring time that is due now and has not rung on this device, or null. Outside the ring hours, with the alarm
    /// off or stopped for today, nothing is due. After a pause (PC asleep, phone off) only the latest time rings, once.
    /// </summary>
    public static long? DueSlot(PendingAlarmSettings s, long now, long lastRung, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        if (!s.On || Stopped(s, now, zone)) return null;
        int minute = MinuteOfDay(now, zone);
        if (minute < s.FromMin || minute > s.ToMin) return null;
        long? latest = null;
        foreach (long slot in Slots(s, now, zone)) if (slot <= now) latest = slot;
        return latest is long at && at > lastRung ? at : null;
    }

    /// <summary>The next ring time after now, or null when the alarm is off. Stopped for today: tomorrow's first.</summary>
    public static long? NextSlot(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        if (!s.On) return null;
        if (!Stopped(s, now, zone))
            foreach (long slot in Slots(s, now, zone)) if (slot > now) return slot;
        return At(now, s.FromMin, zone, 1);
    }

    /// <summary>
    /// The tasks the alarm rings for: the Active tasks Today's Pending shows now. "DUE" keeps those due today or
    /// earlier; "QUIET" leaves out tasks carried over from an earlier day.
    /// </summary>
    public static List<Item> Ringing(IEnumerable<Item> items, IEnumerable<TaskList>? lists, PendingAlarmSettings s, long now,
        string? leave = null, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        long tomorrow = Clock.StartOfNextDay(now, zone);
        return items.Where(i => !i.Done && TaskLists.ShownInPending(i, lists, now, leave, zone))
            .Where(i => s.RingFor != Due || (i.DueAt is long due && due < tomorrow))
            .Where(i => s.NextDay != Quiet || !TaskLists.CarriedOver(i, lists, now, zone))
            .ToList();
    }

    private static string Hm(int minuteOfDay) => $"{minuteOfDay / 60:00}:{minuteOfDay % 60:00}";

    public static string HoursText(PendingAlarmSettings s) { s = Heal(s); return $"{Hm(s.FromMin)} and {Hm(s.ToMin)}"; }

    /// <summary>"Alarm every 30 min", "Alarm paused for today" or "Alarm is off".</summary>
    public static string Head(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        return !s.On ? "Alarm is off" : Stopped(s, now, zone) ? "Alarm paused for today" : "Alarm every " + GapLabel(s.GapMin);
    }

    /// <summary>"11:30 today", "08:00 tomorrow", "08:00 tomorrow, because the next ring would fall after 22:00" or "never, the alarm is off".</summary>
    public static string NextText(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        if (NextSlot(s, now, zone) is not long next) return "never, the alarm is off";
        string at = Hm(MinuteOfDay(next, zone));
        if (Clock.LocalDate(next, zone) == Clock.LocalDate(now, zone)) return at + " today";
        bool afterHours = !Stopped(s, now, zone) && MinuteOfDay(now, zone) >= s.FromMin;
        return at + " tomorrow" + (afterHours ? $", because the next ring would fall after {Hm(s.ToMin)}" : "");
    }

    /// <summary>
    /// True when the strip on Today's Pending shows a next ring that is no longer the next one: the time passed, the
    /// day turned, or the alarm was switched on or off. The page then writes the strip again.
    /// </summary>
    public static bool StripStale(long? shownNext, long? next) => shownNext != next;

    /// <summary>The second line of the strip on Today's Pending.</summary>
    public static string Sub(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        return s.On ? $"Next ring: {NextText(s, now, zone)} · rings between {HoursText(s)} while tasks are pending"
            : "Turn it on in Settings › Alerts.";
    }

    public static string Title(int pending) =>
        $"{TaskLists.PendingName} · {(pending == 1 ? "1 task" : pending + " tasks")} still pending";

    /// <summary>"11:00 · every 30 min".</summary>
    public static string Tag(PendingAlarmSettings s, long slot, TimeZoneInfo? zone = null) =>
        $"{Hm(MinuteOfDay(slot, zone))} · every {GapLabel(Heal(s).GapMin)}";

    public static string Note(PendingAlarmSettings s, long now, TimeZoneInfo? zone = null)
    {
        s = Heal(s);
        string end = Hm(s.ToMin), start = Hm(s.FromMin);
        return $"Next ring: {NextText(s, now, zone)}. " + (s.NextDay == Quiet
            ? $"Tasks still pending at {end} stay in the list; the alarm does not ring for them tomorrow."
            : $"Tasks still pending at {end} stay in the list and the alarm starts again tomorrow at {start}.");
    }

    public const string AllDone = "Everything is done. The alarm stays quiet until a task is pending again.";

    public static string StoppedMessage(PendingAlarmSettings s) =>
        $"Alarm stopped for today. It starts again tomorrow at {Hm(Heal(s).FromMin)} if tasks are still pending.";

    /// <summary>"08:00" ⇄ 480. Null for text that is not a time of day.</summary>
    public static int? ParseTime(string? text)
    {
        var parts = (text ?? "").Trim().Split(':', '.');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)) return null;
        return h is >= 0 and <= 23 && m is >= 0 and <= 59 ? h * 60 + m : null;
    }

    public static string TimeText(int minuteOfDay) => Hm(Math.Clamp(minuteOfDay, 0, 1439));
}
