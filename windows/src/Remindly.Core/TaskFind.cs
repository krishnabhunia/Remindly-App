namespace Remindly.Core;

/// <summary>What a search for lists and tasks found (round 3, step 4).</summary>
public sealed record TaskSearchResult(List<TaskList> Lists, bool Unsorted, List<Item> Tasks)
{
    public int ListCount => Lists.Count + (Unsorted ? 1 : 0);
    public bool Nothing => ListCount == 0 && Tasks.Count == 0;
}

/// <summary>
/// Round 3, step 4 (approved 12 Dec 2026): one search for list names and task names, and Sort and Filter for
/// lists and for tasks. Pure rules; the Windows page (design A) shows them.
/// </summary>
public static class TaskFind
{
    public const string Hint = "Search lists and tasks";

    // ───────────── search ─────────────
    public const string ScopeAll = "ALL", ScopeLists = "LISTS", ScopeTasks = "TASKS";
    public static readonly (string Code, string Label)[] Scopes =
        { (ScopeAll, "Lists and tasks"), (ScopeLists, "Lists only"), (ScopeTasks, "Tasks only") };

    public static bool Contains(string? text, string query) =>
        query.Trim().Length > 0 && (text ?? "").Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Lists whose name has the words, and tasks whose name or notes have them — Active and Done alike, from every
    /// list. Lists keep Today's Pending first, then pinned, then A to Z; tasks are Active first (earliest due first).
    /// </summary>
    public static TaskSearchResult Search(string query, string scope, IEnumerable<TaskList> lists, IEnumerable<Item> tasks,
        bool unsortedHasTasks)
    {
        var live = TaskLists.Live(lists);
        var pending = TaskLists.Pending(live);
        var foundLists = scope == ScopeTasks ? new List<TaskList>() : live.Where(l => Contains(l.Name, query))
            .OrderByDescending(l => l.Id == pending?.Id).ThenByDescending(l => l.Pinned)
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // 2.43: Un-grouped is a standing list again, found by its name.
        bool unsorted = scope != ScopeTasks && unsortedHasTasks && Contains(TaskLists.UngroupedName, query);
        var foundTasks = scope == ScopeLists ? new List<Item>() : tasks
            .Where(i => i.Tab == Tab.TASKS && i.DeletedAt == null && (Contains(i.Title, query) || Contains(i.Notes, query)))
            .OrderBy(i => i.Done).ThenBy(i => i.Done ? -(i.DoneAt ?? i.CreatedAt) : i.DueAt ?? long.MaxValue)
            .ThenBy(i => i.CreatedAt).ThenBy(i => i.Id).ToList();
        return new TaskSearchResult(foundLists, unsorted, foundTasks);
    }

    // ───────────── sort lists ─────────────
    public const string ListName = "NAME", ListActive = "ACTIVE", ListProgress = "PROGRESS", ListNewest = "NEWEST",
        ListType = "TYPE", ListRecent = "RECENT";
    public static readonly (string Code, string Label)[] ListSorts =
    {
        (ListName, "Name"), (ListActive, "Most active tasks"), (ListProgress, "Progress"), (ListNewest, "Newest list first"),
        (ListType, "Type (Recursive first)"), (ListRecent, "Recently changed"),
    };

    /// <summary>A list with the counts its sort needs. <paramref name="LastChange"/> is the latest change to the list or a task in it.</summary>
    public sealed record ListStat(TaskList List, int Active, int Done, long LastChange)
    {
        public double Progress => Active + Done == 0 ? 0 : (double)Done / (Active + Done);
    }

    /// <summary>
    /// The lists in the chosen order. Reversed flips that order. Whatever the sort, Today's Pending is first and
    /// pinned lists come before the others (the sort holds inside each part).
    /// </summary>
    public static List<TaskList> SortLists(IEnumerable<ListStat> stats, string sort, bool reversed, long? pendingId)
    {
        var all = stats.ToList();
        IOrderedEnumerable<ListStat> ordered = sort switch
        {
            ListActive => all.OrderByDescending(s => s.Active),
            ListProgress => all.OrderByDescending(s => s.Progress),
            ListNewest => all.OrderByDescending(s => s.List.CreatedAt),
            ListType => all.OrderByDescending(s => TaskListCycle.IsRecursive(s.List)),
            ListRecent => all.OrderByDescending(s => s.LastChange),
            _ => all.OrderBy(s => s.List.Name, StringComparer.OrdinalIgnoreCase),
        };
        var list = ordered.ThenBy(s => s.List.Name, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.List.Id).ToList();
        if (reversed) list.Reverse();
        return list.OrderByDescending(s => s.List.Id == pendingId).ThenByDescending(s => s.List.Pinned).Select(s => s.List).ToList();
    }

    public static string ListSortLabel(string sort) => Label(ListSorts, sort, ListName);

    /// <summary>Round 3, step 6: the list order the page starts with (Settings → Tasks &amp; lists). An unknown code is Name.</summary>
    public static string StartListSort(string? setting)
    {
        var code = (setting ?? "").Trim().ToUpperInvariant();
        return ListSorts.Any(s => s.Code == code) ? code : ListName;
    }

    /// <summary>The list order in use: the one picked in this session, else the default from Settings.</summary>
    public static string EffectiveListSort(string? chosen, string? setting) =>
        chosen != null && ListSorts.Any(s => s.Code == chosen) ? chosen : StartListSort(setting);

    // ───────────── filter lists ─────────────
    public const string TypeAll = "ALL", TypeNormal = "NORMAL", TypeRecursive = "RECURSIVE";
    public static readonly (string Code, string Label)[] ListTypes =
        { (TypeAll, "All lists"), (TypeNormal, "Normal lists"), (TypeRecursive, "Recursive lists") };

    public static bool ListMatches(TaskList list, string type) =>
        type == TypeRecursive ? TaskListCycle.IsRecursive(list) : type != TypeNormal || !TaskListCycle.IsRecursive(list);

    // ───────────── sort tasks ─────────────
    /// <summary>No choice made on this PC yet: the order the phone uses for this tab.</summary>
    public const string TaskPhone = "PHONE";
    public const string TaskDue = "DUE", TaskAdded = "ADDED", TaskPriority = "PRIORITY", TaskName = "NAME";
    public static readonly (string Code, string Label)[] TaskSorts =
        { (TaskDue, "Due date (grouped)"), (TaskAdded, "Day added"), (TaskPriority, "Priority"), (TaskName, "Name") };

    /// <summary>
    /// The Sort menu's lines for tasks. When the phone already sorts by date, "Due date (grouped)" is that order;
    /// otherwise the phone's own order is offered first, so following the phone stays possible.
    /// </summary>
    public static List<(string Code, string Label)> TaskSortChoices(string phoneSort)
    {
        var choices = TaskSorts.ToList();
        if (phoneSort != "DATE") choices.Insert(0, (TaskPhone, "As on the phone · " + PhoneSortLabel(phoneSort)));
        return choices;
    }

    public static string PhoneSortLabel(string phoneSort) => phoneSort switch
    { "PRIORITY" => "Priority groups", "GROUP" => "Groups", "NONE" => "Order added", _ => "Due date" };

    /// <summary>The line that is ticked: with nothing chosen it is the phone's order, which is "Due date" when the phone sorts by date.</summary>
    public static string EffectiveTaskSort(string? chosen, string phoneSort) =>
        chosen is TaskDue or TaskAdded or TaskPriority or TaskName ? chosen : phoneSort == "DATE" ? TaskDue : TaskPhone;

    /// <summary>Round 3, step 6: the task order the page starts with, or null for the phone's own order.</summary>
    public static string? StartTaskSort(string? setting)
    {
        var code = (setting ?? "").Trim().ToUpperInvariant();
        return TaskSorts.Any(s => s.Code == code) ? code : null;
    }

    /// <summary>The choices for "Default sort for tasks": the phone's order first, then the four sorts.</summary>
    public static List<(string Code, string Label)> StartTaskSortChoices(string phoneSort)
    {
        var choices = new List<(string Code, string Label)> { ("", "As on the phone · " + PhoneSortLabel(phoneSort)) };
        choices.AddRange(TaskSorts);
        return choices;
    }

    /// <summary>The task order to use: the one picked in this session, else the default from Settings, else the phone's.</summary>
    public static string? ChosenTaskSort(string? chosen, bool picked, string? setting) => picked ? chosen : StartTaskSort(setting);

    public static string TaskSortLabel(string? chosen, string phoneSort)
    {
        var code = EffectiveTaskSort(chosen, phoneSort);
        return TaskSortChoices(phoneSort).First(c => c.Code == code).Label;
    }

    /// <summary>"Today · Mon, 14 Dec": the date every card of Today's Pending shows (2.38). No time.</summary>
    public static string TodayLabel(long now, TimeZoneInfo? zone = null) =>
        "Today · " + Clock.LocalDate(now, zone).ToString("ddd, dd MMM", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Inside Today's Pending every task counts as today's (2.38, display only — the stored due date is untouched).
    /// The day groups (Overdue, Today, Tomorrow, later days, No date) become one group "Today · Mon, 14 Dec", in the
    /// order they had; groups of another sort (priority, name, day added…) are left as they are.
    /// </summary>
    public static List<DayGroup<Item>> AsToday(IEnumerable<DayGroup<Item>> groups, long now, TimeZoneInfo? zone = null)
    {
        static bool Day(string key) => key is "overdue" or "none" || DateTime.TryParseExact(key, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
        var result = new List<DayGroup<Item>>();
        DayGroup<Item>? today = null;
        foreach (var group in groups)
        {
            if (!Day(group.Key)) { result.Add(group); continue; }
            if (today == null) { today = new DayGroup<Item>("today", TodayLabel(now, zone), new List<Item>()); result.Add(today); }
            today.Items.AddRange(group.Items);
        }
        return result;
    }

    /// <summary>
    /// True when a group made by <see cref="AsToday"/> is the one Today group, so its heading already shows today's
    /// date. Under another sort the heading is a priority or "All", and each row shows the date itself.
    /// </summary>
    public static bool HeadingIsToday(string groupKey) => groupKey == "today";

    /// <summary>
    /// Tasks in the chosen order. Due date keeps the day groups (Overdue, Today, …); the phone's order keeps its own
    /// groups; Day added (newest first), Priority (Urgent first) and Name (A to Z) are one flat group. Reversed
    /// flips the groups and the rows inside them.
    /// </summary>
    public static List<DayGroup<Item>> GroupTasks(IEnumerable<Item> items, string? chosen, bool reversed, bool doneView, long now,
        string phoneSort, Tab tab, bool insideTaskList, TimeZoneInfo? zone = null)
    {
        var list = items.ToList();
        var code = EffectiveTaskSort(chosen, phoneSort);
        List<DayGroup<Item>> groups;
        if (code is TaskDue or TaskPhone)
            groups = ItemRules.GroupForSort(list, doneView, now, code == TaskDue ? "DATE" : phoneSort, tab, insideTaskList, zone);
        else
        {
            IEnumerable<Item> flat = code switch
            {
                TaskAdded => list.OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id),
                TaskPriority => list.OrderBy(i => PriorityNames.Rank(i.Priority)).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Id),
                _ => list.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Id),
            };
            string label = code switch { TaskAdded => "Sorted by day added", TaskPriority => "Sorted by priority", _ => "Sorted by name" };
            groups = list.Count == 0 ? new() : new() { new DayGroup<Item>("sorted:" + code, label, flat.ToList()) };
        }
        if (!reversed) return groups;
        groups.Reverse();
        return groups.Select(g => new DayGroup<Item>(g.Key, g.Key.StartsWith("sorted:") ? g.Label + " · reversed" : g.Label,
            Enumerable.Reverse(g.Items).ToList())).ToList();
    }

    // ───────────── filter tasks ─────────────
    public const string PriorityAny = "ANY", PriorityWith = "WITH";
    public const string DueAny = "ANY", DueDated = "DATED", DueUndated = "UNDATED";
    public static readonly (string Code, string Label)[] PriorityFilters = { (PriorityAny, "Any priority"), (PriorityWith, "With a priority only") };
    public static readonly (string Code, string Label)[] DueFilters = { (DueAny, "Any"), (DueDated, "Has a due date"), (DueUndated, "No due date") };

    public static bool TaskMatches(Item item, string priority, string due) =>
        (priority != PriorityWith || item.Priority != null) &&
        (due == DueDated ? item.DueAt != null : due != DueUndated || item.DueAt == null);

    public static int TaskFilterCount(string priority, string due) => (priority == PriorityWith ? 1 : 0) + (due is DueDated or DueUndated ? 1 : 0);
    public static int ListFilterCount(string type) => type is TypeNormal or TypeRecursive ? 1 : 0;
    public static string FilterLabel(int on) => on > 0 ? $"Filter · {on} on" : "Filter";

    private static string Label((string Code, string Label)[] options, string code, string fallback) =>
        options.FirstOrDefault(o => o.Code == code) is { Code: not null } found ? found.Label : options.First(o => o.Code == fallback).Label;
}
