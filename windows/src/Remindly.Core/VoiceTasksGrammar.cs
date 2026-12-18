using System.Globalization;
using System.Text.RegularExpressions;

namespace Remindly.Core;

public enum VoiceTaskAction
{
    Rename, Notes, Done, Active, Move, Date, ClearDate, Snooze, Delete, Restore, RestoreAll, Forever, Empty,
    NewList, NewRecursive, RenameList, Cycle, Colour, Duplicate, Pin, Unpin, Reset, DeleteList,
    EditTask, EditList, Share, Copy
}

public sealed record VoiceTaskRequest(VoiceTaskAction Action, string Target, string Value = "");

/// <summary>Anchored sentence forms only. No fuzzy matches or implicit destructive verbs.</summary>
public static class VoiceTasksGrammar
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly (VoiceTaskAction Action, Regex Pattern)[] Rules = BuildRules();

    private static (VoiceTaskAction, Regex)[] BuildRules()
    {
        var patterns = new (VoiceTaskAction Action, string Form)[]
        {
            (VoiceTaskAction.Empty, @"empty (?:the )?bin"),
            (VoiceTaskAction.RestoreAll, @"restore (?:all|everything)(?: from (?:the )?bin)?"),
            (VoiceTaskAction.Forever, @"(?:delete forever|permanently delete) (.+)"),
            (VoiceTaskAction.Forever, @"delete (.+) forever"),
            (VoiceTaskAction.Restore, @"restore (.+?)(?: from (?:the )?bin)?"),
            (VoiceTaskAction.NewRecursive, @"(?:create|add|new) (?:a )?(?:new )?recursive list (?:called |named )?(.+)"),
            (VoiceTaskAction.NewList, @"(?:create|add|new) (?:a )?(?:new )?(?:normal )?list (?:called |named )?(.+)"),
            (VoiceTaskAction.RenameList, @"(?:rename|edit|change) (?:the )?list (.+?) to (.+)"),
            (VoiceTaskAction.RenameList, @"(?:rename|edit|change) (?:the )?(.+) list to (.+)"),
            (VoiceTaskAction.Colour, @"(?:set |change )?(?:the )?(?:list )?colou?r (?:of |for )?(?:list )?(.+?) (?:to )?(\S+)"),
            (VoiceTaskAction.Cycle, @"(?:make|set|change) (?:the )?(?:list )?(.+?) (?:to )?(normal|recursive(?: .+)?)"),
            (VoiceTaskAction.Pin, @"pin (.+)"),
            (VoiceTaskAction.Unpin, @"unpin (.+)"),
            (VoiceTaskAction.Share, @"share (.+)"),
            (VoiceTaskAction.Copy, @"copy (this list)"),
            (VoiceTaskAction.Copy, @"copy (?:the )?list (.+)"),
            (VoiceTaskAction.Copy, @"copy (.+) list"),
            (VoiceTaskAction.Duplicate, @"duplicate (.+)"),
            (VoiceTaskAction.Reset, @"reset (.+?)(?: now)?"),
            (VoiceTaskAction.DeleteList, @"delete (this list)"),
            (VoiceTaskAction.DeleteList, @"delete (?:the )?list (.+)"),
            (VoiceTaskAction.DeleteList, @"delete (?:the )?(.+) list"),
            (VoiceTaskAction.ClearDate, @"(?:remove|clear) (?:the )?(?:due )?date (?:from|for|of|on) (.+)"),
            (VoiceTaskAction.Date, @"(?:change|set|move) (?:the )?(?:due )?date (?:of|for|on) (.+) (?:to|for) (.+)"),
            (VoiceTaskAction.Notes, @"(?:set|edit|change) (?:the )?notes? (?:for|of|on) (.+?) to (.+)"),
            (VoiceTaskAction.Notes, @"(?:remove|clear) (?:the )?notes? (?:for|of|on|from) (.+)"),
            (VoiceTaskAction.Rename, @"(?:edit|rename|change) (?:the )?(?:title of )?(.+?) to (.+)"),
            (VoiceTaskAction.EditList, @"edit (this list)"),
            (VoiceTaskAction.EditList, @"edit (?:the )?list (.+)"),
            (VoiceTaskAction.EditList, @"edit (?:the )?(.+) list"),
            (VoiceTaskAction.EditTask, @"edit (.+)"),
            (VoiceTaskAction.Done, @"(?:mark|set|make) (.+?) (?:as )?(?:done|complete|completed)"),
            (VoiceTaskAction.Active, @"(?:mark|set|make) (.+?) (?:as )?(?:active|incomplete)"),
            (VoiceTaskAction.Done, @"(?:complete|done|tick|mark done) (.+)"),
            (VoiceTaskAction.Active, @"(?:activate|reopen|untick|mark active|back to active) (.+)"),
            (VoiceTaskAction.Snooze, @"snooze (.+?)(?: for (.+))?"),
            (VoiceTaskAction.Date, @"move (.+) to (today|tomorrow)"),
            (VoiceTaskAction.Move, @"move (.+) (?:to|into) (.+)"),
            (VoiceTaskAction.Delete, @"(?:delete|remove) (.+?)(?: to (?:the )?bin)?"),
            (VoiceTaskAction.Date, @"(?:set|schedule|reschedule) (.+) (?:to|for|on) (.+)")
        };
        return patterns.Select(r => (r.Action, new Regex("^" + r.Form + "$", Options))).ToArray();
    }

    public static string Clean(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', '!', '?', ',', ';', ':');

    public static VoiceTaskRequest? Parse(string text)
    {
        var sentence = Clean(text);
        if (SameName(sentence, "delete forever")) return new(VoiceTaskAction.Forever, "");
        if (SameName(sentence, "share this list") || SameName(sentence, "share list") ||
            SameName(sentence, "copy full list")) return null; // Current page actions, including Learn.
        foreach (var (action, pattern) in Rules)
        {
            var match = pattern.Match(sentence);
            if (match.Success) return new(action, match.Groups[1].Value, match.Groups[2].Value);
        }
        return null;
    }

    public static bool SameName(string? a, string b) => string.Equals(a?.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    public static List<TaskList> FindLists(string spoken, IEnumerable<TaskList> source)
    {
        var lists = source.ToList();
        var matches = lists.Where(l => SameName(l.Name, spoken)).ToList();
        if (matches.Count > 0) return matches;
        var name = BareListName(spoken);
        return lists.Where(l => SameName(l.Name, name)).ToList();
    }

    public static string BareListName(string spoken)
    {
        var name = Regex.Replace(spoken, @"^(?:the |my )?(?:list )?| list$", "", Options).Trim();
        return SameName(name.Replace("’", "").Replace("'", ""), "todays pending") ? TaskLists.PendingName : name;
    }

    public static List<Item> FindTasks(string spoken, IEnumerable<Item> source, IEnumerable<TaskList> lists)
    {
        var items = source.Where(i => i.Tab == Tab.TASKS && i.DeletedAt == null).ToList();
        var exact = items.Where(i => SameName(i.Title, spoken)).ToList();
        if (exact.Count != 0) return exact;
        var name = Regex.Replace(spoken, @"^(?:the )?task ", "", Options);
        var byName = items.Where(i => SameName(i.Title, name)).ToList();
        if (byName.Count != 0) return byName;
        // "Pay rent in Home" distinguishes two tasks, including when a list name has several words.
        for (var split = name.IndexOf(" in ", StringComparison.OrdinalIgnoreCase); split > 0;
             split = name.IndexOf(" in ", split + 1, StringComparison.OrdinalIgnoreCase))
        {
            var ids = FindLists(name[(split + 4)..], TaskLists.Live(lists)).Select(l => l.Id).ToHashSet();
            var found = items.Where(i => SameName(i.Title, name[..split]) &&
                TaskLists.HomeIdOf(i, lists) is long id && ids.Contains(id)).ToList();
            if (found.Count != 0) return found;
        }
        return [];
    }

    public static long? Destination(VoiceCommand parsed, VoiceMode mode, long? selected, IEnumerable<TaskList> lists)
    {
        if (parsed.ListId != null) return parsed.ListId;
        if (parsed.ListName == null && mode == VoiceMode.Add &&
            VoiceCommands.Parse(parsed.Heard, VoiceMode.Command, lists).Kind != VoiceKind.Add && selected is > 0)
            return selected;
        return TaskLists.Pending(lists)?.Id ?? TaskLists.PendingId;
    }

    public static bool MissingList(string text, IEnumerable<TaskList>? lists = null)
    {
        if (Regex.IsMatch(text, @" (?:to|into|in|on) (?:(?:the |my )?list .+|.+ list)$", Options)) return true;
        // A deleted destination must not quietly become part of a new task title. A phrase
        // such as “Go to the bank” is still a valid standalone title in other cases.
        return lists != null && lists.Any(l => l.DeletedAt != null &&
            new[] { " to ", " in ", " into ", " on " }.Any(word =>
                text.EndsWith(word + l.Name, StringComparison.OrdinalIgnoreCase)));
    }

    private static readonly string[] Numbers =
        ["zero","one","two","three","four","five","six","seven","eight","nine","ten","eleven","twelve",
        "thirteen","fourteen","fifteen","sixteen","seventeen","eighteen","nineteen","twenty"];

    private static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        ? n : text switch
        {
            "thirty" => 30, "forty" => 40, "forty five" or "forty-five" => 45, "fifty" => 50, "sixty" => 60,
            _ => Array.IndexOf(Numbers, text)
        };

    public static int? SnoozeMinutes(string text, int defaultMinutes)
    {
        if (text.Length == 0) return defaultMinutes;
        var m = Regex.Match(text.ToLowerInvariant(), @"^(.+) (min(?:ute)?s?|hours?)$", Options);
        if (!m.Success) return null;
        long minutes = Number(m.Groups[1].Value) * (m.Groups[2].Value.StartsWith('h') ? 60L : 1);
        return minutes is >= 1 and <= 1440 ? (int)minutes : null;
    }

    private static int? Minute(string time)
    {
        var clean = time.ToLowerInvariant().Replace(".", "");
        if (clean == "noon") return 720;
        if (clean == "midnight") return 0;
        var m = Regex.Match(clean, @"^([a-z]+|\d{1,2})(?:[: ](\d{2}|thirty|fifteen|forty five))? ?(am|pm)?$", Options);
        if (!m.Success) return null;
        int hour = Number(m.Groups[1].Value);
        int minute = m.Groups[2].Success ? Number(m.Groups[2].Value) : 0;
        if (minute is < 0 or > 59) return null;
        if (m.Groups[3].Success)
        {
            if (hour is < 1 or > 12) return null;
            hour = hour % 12 + (m.Groups[3].Value == "pm" ? 12 : 0);
        }
        else if (hour is < 0 or > 23 || (!clean.Contains(':') && hour is >= 1 and <= 12)) return null;
        return hour * 60 + minute;
    }

    private static int DayNumber(string word)
    {
        var names = CultureInfo.InvariantCulture.DateTimeFormat;
        for (int i = 1; i <= 7; i++)
            if (SameName(names.DayNames[i % 7], word) || SameName(names.AbbreviatedDayNames[i % 7], word)) return i;
        return 0;
    }

    /// <summary>No permissive DateTime.Parse fallback: a bare "at nine" must not schedule the wrong day.</summary>
    public static (long At, bool HasTime)? Due(string text, long now, int defaultMinute, TimeZoneInfo? zone = null)
    {
        var parts = text.ToLowerInvariant().Split(" at ", 2);
        int? minute = parts.Length == 1 ? defaultMinute : Minute(parts[1]);
        if (!minute.HasValue) return null;
        var today = Clock.LocalDate(now, zone);
        var day = parts[0];
        DateTime date;
        if (day == "today") date = today;
        else if (day == "tomorrow") date = today.AddDays(1);
        else if (day == "day after tomorrow") date = today.AddDays(2);
        else if (DayNumber(day.StartsWith("next ", StringComparison.Ordinal) ? day[5..] : day) is int dow && dow > 0)
        {
            int delta = (dow - Recurrence.IsoDow(today) + 7) % 7;
            date = today.AddDays(delta == 0 ? 7 : delta);
        }
        else if (!DateTime.TryParseExact(day, ["d MMMM yyyy", "d MMM yyyy", "yyyy-MM-dd", "d/M/yyyy"],
                     CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) return null;
        if (date.Year is < 1970 or > 9998) return null;
        return (Clock.FromLocal(date.AddMinutes(minute.Value), zone), parts.Length == 2);
    }

    public static (string Name, string Schedule) SplitCycle(string text)
    {
        var m = Regex.Match(text, @"^(.+?) ((?:every |daily|weekly|monthly|at ).*)$", Options);
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (text, "");
    }

    public static TaskList? WithCycle(TaskList list, string schedule, long now)
    {
        if (SameName(schedule, "normal")) return TaskListCycle.WithType(list, false, null, null, 1, null, 0, now);
        var rule = Regex.Replace(schedule.ToLowerInvariant(), "^recursive *", "", Options);
        if (rule.StartsWith("at ", StringComparison.Ordinal)) rule = "daily " + rule;
        var parts = rule.Split(" at ", 2);
        var minute = parts.Length == 2 ? Minute(parts[1]) : 0;
        if (minute == null) return null;
        string mode, unit = "D"; int n = 1;
        List<int> days = new();
        if (parts[0] is "" or "every day" or "daily") mode = "DAILY";
        else if (Regex.Match(parts[0], @"^every (.+) (day|week|month)s?$", Options) is { Success: true } m)
        {
            mode = "EVERY_N";
            unit = m.Groups[2].Value[..1].ToUpperInvariant();
            n = Number(m.Groups[1].Value);
            if (n is < 1 or > 99) return null;
        }
        else
        {
            mode = parts[0].StartsWith("monthly", StringComparison.Ordinal) ? "MONTHLY" : "WEEKLY";
            var values = Regex.Replace(parts[0], @"^(?:weekly|monthly|every)(?: on)?\s*", "", Options);
            foreach (var value in values.Split([",", " and ", " "], StringSplitOptions.RemoveEmptyEntries))
            {
                int day = mode == "MONTHLY" ? Number(value) : DayNumber(value);
                if (day is < 1 or > 31) return null;
                days.Add(day);
            }
            if (days.Count == 0) return null;
        }
        return TaskListCycle.WithType(list, true, mode, days, n, unit, minute.Value, now);
    }

    public static string? Colour(string spoken) => spoken.ToLowerInvariant() switch
    {
        "indigo" or "blue" => TaskListCycle.Colors[0], "teal" => TaskListCycle.Colors[1],
        "orange" => TaskListCycle.Colors[2], "red" => TaskListCycle.Colors[3],
        "purple" or "violet" => TaskListCycle.Colors[4], "cyan" => TaskListCycle.Colors[5],
        "green" => TaskListCycle.Colors[6], "pink" => TaskListCycle.Colors[7],
        _ => TaskListCycle.CleanColor(spoken)
    };
}
