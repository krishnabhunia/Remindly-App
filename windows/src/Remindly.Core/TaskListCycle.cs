namespace Remindly.Core;

/// <summary>A reset worked out for one Recursive list: the list with its stamp, and only the tasks that change.</summary>
public sealed record ListReset(TaskList List, List<Item> Items);

/// <summary>
/// Recursive task lists (approved designs of 9-12 Dec 2026): every task of the list returns to Active at each
/// cycle boundary. A boundary is the reset time on a cycle day, so the PC and the phone work out the same
/// moment whichever of them runs first. The same rules are in Android's TaskListCycle.kt.
/// </summary>
public static class TaskListCycle
{
    public const string Recursive = "RECURSIVE";
    public static readonly string[] Modes = { "DAILY", "WEEKLY", "MONTHLY", "EVERY_N" };
    public static readonly string[] Colors = { "#4338CA", "#0F766E", "#C2410C", "#B42318", "#7E22CE", "#0E7490", "#3F6212", "#9D174D" };
    private static readonly string[] DayNames = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
    private const int SearchDays = 3700;

    public static bool IsRecursive(TaskList? list) =>
        list != null && string.Equals(list.Type?.Trim(), Recursive, StringComparison.OrdinalIgnoreCase);

    public static string Mode(TaskList list) => Array.IndexOf(Modes, list.CycleMode) >= 0 ? list.CycleMode! : "DAILY";
    public static int ResetMinuteOf(TaskList list) => Math.Clamp(list.ResetMinute, 0, 1439);
    public static int EveryN(TaskList list) => Math.Clamp(list.CycleN, 1, 99);
    public static string Unit(TaskList list) => list.CycleUnit is "W" or "M" ? list.CycleUnit : "D";

    /// <summary>"#RRGGBB" in upper case, or null when the text is not a colour.</summary>
    public static string? CleanColor(string? color)
    {
        var c = color?.Trim() ?? "";
        if (c.Length != 7 || c[0] != '#') return null;
        for (int k = 1; k < 7; k++) if (!Uri.IsHexDigit(c[k])) return null;
        return c.ToUpperInvariant();
    }

    private static long From(TaskList list) => list.CycleFrom ?? list.CreatedAt;

    private static bool IsCycleDay(TaskList list, DateTime day, DateTime anchor)
    {
        switch (Mode(list))
        {
            case "WEEKLY":
            {
                var days = (list.CycleDays ?? new()).Where(d => d is >= 1 and <= 7).ToHashSet();
                if (days.Count == 0) days.Add(Recurrence.IsoDow(anchor));
                return days.Contains(Recurrence.IsoDow(day));
            }
            case "MONTHLY":
            {
                var days = (list.CycleDays ?? new()).Where(d => d is >= 1 and <= 31).ToList();
                if (days.Count == 0) days.Add(anchor.Day);
                int length = DateTime.DaysInMonth(day.Year, day.Month);
                return days.Any(d => Math.Min(d, length) == day.Day);
            }
            case "EVERY_N":
            {
                int n = EveryN(list);
                if (Unit(list) == "M")
                {
                    int months = (day.Year - anchor.Year) * 12 + day.Month - anchor.Month;
                    return months % n == 0 && day.Day == Math.Min(anchor.Day, DateTime.DaysInMonth(day.Year, day.Month));
                }
                int span = (Unit(list) == "W" ? 7 : 1) * n;
                return (int)(day - anchor).TotalDays % span == 0;
            }
            default: return true;
        }
    }

    private static long BoundaryOn(TaskList list, DateTime day, TimeZoneInfo? zone) =>
        Clock.FromLocal(day.AddMinutes(ResetMinuteOf(list)), zone);

    /// <summary>The newest reset moment at or before [now], counted only after the list became Recursive.</summary>
    public static long? LastBoundary(TaskList list, long now, TimeZoneInfo? zone = null)
    {
        if (!IsRecursive(list)) return null;
        long from = From(list);
        var anchor = Clock.LocalDate(from, zone);
        var day = Clock.LocalDate(now, zone);
        for (int g = 0; g < SearchDays; g++, day = day.AddDays(-1))
        {
            long at = BoundaryOn(list, day, zone);
            if (at <= from) return null;
            if (at <= now && IsCycleDay(list, day, anchor)) return at;
        }
        return null;
    }

    /// <summary>The first reset moment after [now].</summary>
    public static long? NextBoundary(TaskList list, long now, TimeZoneInfo? zone = null)
    {
        if (!IsRecursive(list)) return null;
        long from = From(list);
        var anchor = Clock.LocalDate(from, zone);
        var day = Clock.LocalDate(now, zone);
        for (int g = 0; g < SearchDays; g++, day = day.AddDays(1))
        {
            long at = BoundaryOn(list, day, zone);
            if (at > now && at > from && IsCycleDay(list, day, anchor)) return at;
        }
        return null;
    }

    private static long Stamp(long boundary, long old) => Math.Max(boundary, old == long.MaxValue ? old : old + 1);

    /// <summary>The same time of day on the boundary's date; a time before the reset time lands on the next day.</summary>
    private static long MovedDue(long due, long boundary, TimeZoneInfo? zone)
    {
        var moved = Clock.ToLocal(boundary, zone).Date + Clock.ToLocal(due, zone).TimeOfDay;
        long at = Clock.FromLocal(moved, zone);
        return at < boundary ? Clock.FromLocal(moved.AddDays(1), zone) : at;
    }

    /// <summary>
    /// The scheduled reset, or null when none is due. Several missed cycles are one reset. A task ticked after
    /// the boundary stays Done for the new cycle. Changed records are stamped from the boundary, not from the
    /// clock of whichever device applies the reset, so a later tick made on another device still wins.
    /// </summary>
    public static ListReset? Due(TaskList list, IEnumerable<Item> members, long now, TimeZoneInfo? zone = null)
    {
        if (LastBoundary(list, now, zone) is not long boundary) return null;
        // The list's stamp says the reset was applied to the tasks that were here then. A task that still shows a
        // tick from before the boundary came in later (by sync, or from a backup) and is brought in line on its own.
        bool fresh = boundary > (list.LastResetAt ?? 0);
        var changed = new List<Item>();
        foreach (var item in members)
        {
            if (item.Tab != Tab.TASKS || item.DeletedAt != null) continue;
            bool revive = item.Done && (item.DoneAt ?? 0) < boundary;
            if (!fresh && !revive) continue;
            var next = revive ? item with { Done = false, DoneAt = null, ReturnAt = null } : item;
            if (!next.Done)
            {
                if (next.DueAt is long due && due < boundary) next = next with { DueAt = MovedDue(due, boundary, zone) };
                if (next.SnoozedUntil != null) next = next with { SnoozedUntil = null };
            }
            if (next != item) changed.Add(next with { UpdatedAt = Stamp(boundary, item.UpdatedAt) });
        }
        if (!fresh) return changed.Count == 0 ? null : new ListReset(list, changed);
        return new ListReset(list with { LastResetAt = boundary, UpdatedAt = Stamp(boundary, list.UpdatedAt) }, changed);
    }

    /// <summary>Reset now: every Done task back to Active. A due date on another day moves to today, time kept.</summary>
    public static List<Item> ResetNow(IEnumerable<Item> members, long now, TimeZoneInfo? zone = null)
    {
        var today = Clock.LocalDate(now, zone);
        var changed = new List<Item>();
        foreach (var item in members)
        {
            if (item.Tab != Tab.TASKS || item.DeletedAt != null || !item.Done) continue;
            var next = item with { Done = false, DoneAt = null, ReturnAt = null, SnoozedUntil = null };
            if (next.DueAt is long due && Clock.LocalDate(due, zone) != today)
                next = next with { DueAt = Clock.FromLocal(today + Clock.ToLocal(due, zone).TimeOfDay, zone) };
            changed.Add(next);
        }
        return changed;
    }

    /// <summary>
    /// The list with a new type and cycle. Turning Recursive on, or changing the cycle, starts counting from
    /// [now]: tasks are kept and Done ones return at the first reset after it. Normal clears the cycle.
    /// </summary>
    public static TaskList WithType(TaskList list, bool recursive, string? mode, IEnumerable<int>? days, int n, string? unit,
        int resetMinute, long now)
    {
        if (!recursive)
            return list with { Type = null, CycleMode = null, CycleDays = null, CycleN = 0, CycleUnit = null, ResetMinute = 0, CycleFrom = null, LastResetAt = null };
        var draft = list with
        {
            Type = Recursive, CycleMode = Array.IndexOf(Modes, mode) >= 0 ? mode : "DAILY",
            CycleDays = (days ?? Array.Empty<int>()).Distinct().OrderBy(d => d).ToList(), CycleN = Math.Clamp(n, 1, 99),
            CycleUnit = unit is "W" or "M" ? unit : "D", ResetMinute = Math.Clamp(resetMinute, 0, 1439),
        };
        bool sameCycle = IsRecursive(list) && Mode(list) == Mode(draft) && EveryN(list) == EveryN(draft) && Unit(list) == Unit(draft) &&
            (list.CycleDays ?? new()).OrderBy(d => d).SequenceEqual(draft.CycleDays!);
        return sameCycle ? draft with { CycleFrom = list.CycleFrom ?? now } : draft with { CycleFrom = now, LastResetAt = null };
    }

    public static string TimeLabel(int minute) => $"{Math.Clamp(minute, 0, 1439) / 60:00}:{Math.Clamp(minute, 0, 1439) % 60:00}";

    /// <summary>"Every day", "Weekly · Mon, Thu", "Monthly · 1, 15", "Every 2 weeks".</summary>
    public static string Label(TaskList list)
    {
        switch (Mode(list))
        {
            case "WEEKLY":
            {
                var days = (list.CycleDays ?? new()).Where(d => d is >= 1 and <= 7).Distinct().OrderBy(d => d).ToList();
                return days.Count == 0 ? "Every week" : days.Count == 7 ? "Every day" : "Weekly · " + string.Join(", ", days.Select(d => DayNames[d - 1]));
            }
            case "MONTHLY":
            {
                var days = (list.CycleDays ?? new()).Where(d => d is >= 1 and <= 31).Distinct().OrderBy(d => d).ToList();
                return days.Count == 0 ? "Every month" : "Monthly · " + string.Join(", ", days);
            }
            case "EVERY_N":
            {
                int n = EveryN(list);
                string unit = Unit(list) switch { "W" => "week", "M" => "month", _ => "day" };
                return n == 1 ? "Every " + unit : $"Every {n} {unit}s";
            }
            default: return "Every day";
        }
    }
}
