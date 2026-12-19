using System.Text;

namespace Remindly.Core;

/// <summary>Task-list wire and membership rules; never mix TASKS with SHOP lists.</summary>
public static class TaskLists
{
    /// <summary>Un-grouped (2.43): the standing place of every task without a list. It has no record, like Android's list 0.</summary>
    public const long UngroupedId = 0;
    public const long UnsortedId = UngroupedId;
    public const string UngroupedName = "Un-grouped";
    public static bool Reserved(string? name) => name != null &&
        (string.Equals(name.Trim(), "Unsorted", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(name.Trim(), UngroupedName, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(name.Trim(), "Ungrouped", StringComparison.OrdinalIgnoreCase));
    /// <summary>A name a new list (or a rename) may take: not empty and not one of the reserved names.</summary>
    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && !Reserved(name);

    /// <summary>
    /// A name a stored list may have. Only "Unsorted" was refused before 2.43, so a list that was named
    /// "Un-grouped" or "Ungrouped" then is still a list, with its tasks; it is simply renamed when it is next edited.
    /// </summary>
    public static bool StoredName(string? name) => !string.IsNullOrWhiteSpace(name) &&
        !string.Equals(name.Trim(), "Unsorted", StringComparison.OrdinalIgnoreCase);
    private static string Key(string name) => name.Trim().ToLowerInvariant();

    public static TaskList Heal(TaskList list) => list with
    {
        Name = (list.Name ?? "").Trim(),
        Icon = string.IsNullOrWhiteSpace(list.Icon) ? null : list.Icon.Trim(),
        // Today's Pending shows references (2.43): it is never Recursive, or its reset would reach tasks of other lists.
        Type = TaskListCycle.IsRecursive(list) && !PendingRecord(list) ? TaskListCycle.Recursive : null,
        Color = TaskListCycle.CleanColor(list.Color),
        ParentId = list.ParentId is > 0 && list.ParentId != list.Id ? list.ParentId : null,
        CreatedAt = Math.Max(0, list.CreatedAt),
        UpdatedAt = Math.Max(0, Math.Max(list.UpdatedAt, list.DeletedAt ?? 0)),
    };

    /// <summary>True for the Today's Pending record itself, by its seeded id or its name.</summary>
    public static bool PendingRecord(TaskList? list) => list != null &&
        (list.Id == PendingId || string.Equals((list.Name ?? "").Trim(), PendingName, StringComparison.OrdinalIgnoreCase));

    public static List<TaskList> Live(IEnumerable<TaskList>? lists) => (lists ?? Array.Empty<TaskList>())
        .Where(l => l != null && l.Id > 0 && l.DeletedAt == null && StoredName(l.Name)).ToList();

    public static TaskList? Named(IEnumerable<TaskList>? lists, string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Live(lists).FirstOrDefault(l => Key(l.Name) == Key(name));

    /// <summary>
    /// The list a task lives in, or null for Un-grouped. Today's Pending is never that list (2.43): it holds
    /// references, so a task that 2.30 to 2.41 stored in it lives in Un-grouped and is referenced from there.
    /// </summary>
    public static long? ListIdOf(Item item, IEnumerable<TaskList>? lists)
    {
        if (item.Tab != Tab.TASKS) return null;
        var live = Live(lists);
        long? id = item.ListId is long stamped ? live.FirstOrDefault(l => l.Id == stamped)?.Id : Named(live, item.Group)?.Id;
        return id != null && Pending(live)?.Id == id ? null : id;
    }

    /// <summary>Where a task lives and is counted: its own list, or Un-grouped (<see cref="UngroupedId"/>) without one.</summary>
    public static long? HomeIdOf(Item item, IEnumerable<TaskList>? lists) =>
        item.Tab != Tab.TASKS ? null : ListIdOf(item, lists) ?? UngroupedId;

    /// <summary>Today's Pending is the default list (2.43): it is always there, also before the first task needs it.</summary>
    public static bool NeedsPending(IEnumerable<Item> items, IEnumerable<TaskList>? lists) => Pending(lists) == null;

    // ───────────── Today's Pending holds references (2.43, round 8) ─────────────
    public const string LeaveNextDay = "NEXT_DAY", LeaveNow = "NOW";
    public static string NormalizeLeave(string? code) =>
        string.Equals(code?.Trim(), LeaveNow, StringComparison.OrdinalIgnoreCase) ? LeaveNow : LeaveNextDay;

    /// <summary>
    /// True when the task is referenced from Today's Pending. The stored flag decides; a task from before 2.43 has
    /// none, and then a task without a list of its own is referenced, as 2.38 showed it. One task, two places:
    /// nothing is copied, so Done, an edit or a delete in either place is the same change.
    /// </summary>
    public static bool InPending(Item item, IEnumerable<TaskList>? lists) =>
        item.Tab == Tab.TASKS && item.DeletedAt == null && (item.InPending ?? ListIdOf(item, lists) == null);

    /// <summary>
    /// Whether Today's Pending shows the task now. A Done task stays under Done for the day it was done and leaves
    /// the next morning (or at once, by the setting); it stays Done in its own list. Back to Active shows it again.
    /// </summary>
    public static bool ShownInPending(Item item, IEnumerable<TaskList>? lists, long now, string? leave = null, TimeZoneInfo? zone = null)
    {
        if (!InPending(item, lists)) return false;
        if (!item.Done) return true;
        return NormalizeLeave(leave) == LeaveNextDay && (item.DoneAt ?? now) >= Clock.StartOfDay(now, zone);
    }

    /// <summary>A pending task that was put there before today: it shows the "Carried over" tag.</summary>
    public static bool CarriedOver(Item item, IEnumerable<TaskList>? lists, long now, TimeZoneInfo? zone = null) =>
        !item.Done && InPending(item, lists) && (item.PendingAt ?? item.CreatedAt) is > 0 and var since && since < Clock.StartOfDay(now, zone);

    /// <summary>Referenced from Today's Pending, whether or not the task is in the Bin (<see cref="InPending"/> adds "and not deleted").</summary>
    private static bool Referenced(Item item, IEnumerable<TaskList>? lists) =>
        item.Tab == Tab.TASKS && (item.InPending ?? ListIdOf(item, lists) == null);

    /// <summary>The task with a reference in Today's Pending ("Copy to Today's Pending"). Its own list is not changed.</summary>
    public static Item AddToPending(Item item, IEnumerable<TaskList>? lists, long now) =>
        Settle(item, lists) with { InPending = true, PendingAt = now };

    /// <summary>The task without its reference; it stays in its own list.</summary>
    public static Item RemoveFromPending(Item item, IEnumerable<TaskList>? lists) =>
        Settle(item, lists) with { InPending = false, PendingAt = null };

    /// <summary>
    /// A task that 2.30 to 2.41 stored in Today's Pending gets its real place written: no list (Un-grouped). It stays
    /// referenced, by the same rule as before, so nothing else is written.
    /// </summary>
    public static Item Settle(Item item, IEnumerable<TaskList>? lists) =>
        item.Tab == Tab.TASKS && item.ListId is long id && Pending(lists)?.Id == id ? item with { ListId = null, Group = null } : item;

    /// <summary>
    /// The task in another list (null = Un-grouped). Its reference in Today's Pending moves with it: the flag is
    /// written only when the move alone would change whether the task is referenced (a task from before 2.43 has no flag).
    /// </summary>
    public static Item MoveTo(Item item, TaskList? target, IEnumerable<TaskList>? lists)
    {
        bool was = Referenced(item, lists);
        bool own = target != null && !IsPending(target, lists);
        var moved = Settle(item, lists) with { ListId = own ? target!.Id : null, Group = own ? target!.Name : null };
        return Referenced(moved, lists) == was ? moved : moved with { InPending = was };
    }

    /// <summary>
    /// True when a popup's list choice is a move: the person chose another list than the one the popup opened with
    /// (0 = Un-grouped). The list a task resolves to can change while a popup is open (its list arrives by sync), so
    /// the choice is compared with what the popup showed at opening, never with the list worked out again at saving.
    /// </summary>
    public static bool MoveChosen(long openedHome, long chosen) => chosen != openedHome;

    /// <summary>
    /// An edited task with the list and the tick chosen in its popup. The task is moved only when the person chose
    /// another list than the one the popup opened with (<paramref name="openedHome"/>, 0 = Un-grouped): a change of
    /// the tick alone leaves its place as it is. So a task whose list has not arrived on this PC yet (it shows under
    /// Un-grouped until then) keeps that list, also when the list arrives while the popup is open.
    /// </summary>
    public static Item Edited(Item draft, long openedHome, TaskList? chosen, bool referenced, bool wasReferenced,
        IEnumerable<TaskList>? lists, long now)
    {
        bool sameHome = !MoveChosen(openedHome, chosen?.Id ?? UngroupedId);
        var placed = sameHome ? draft : MoveTo(draft, chosen, lists);
        if (referenced == wasReferenced) return placed;
        return referenced ? AddToPending(placed, lists, now) : RemoveFromPending(placed, lists);
    }

    /// <summary>A new task for a list (0 or null = Un-grouped), with or without a reference in Today's Pending.</summary>
    public static Item Place(Item item, TaskList? list, bool inPending, IEnumerable<TaskList>? lists, long now)
    {
        bool own = list != null && !IsPending(list, lists);
        return item with { ListId = own ? list!.Id : null, Group = own ? list!.Name : null, InPending = inPending, PendingAt = inPending ? now : null };
    }

    public static string NameOf(long? listId, IEnumerable<TaskList>? lists) =>
        listId is > 0 && Live(lists).FirstOrDefault(l => l.Id == listId) is { } list ? list.Name : UngroupedName;

    /// <summary>
    /// The tasks of a list. Today's Pending: the tasks referenced from it (with <paramref name="now"/>, as it shows
    /// them today). Un-grouped (0): the tasks without a list. Any other list: the tasks that live in it.
    /// </summary>
    public static List<Item> Members(IEnumerable<Item> items, long listId, IEnumerable<TaskList>? lists, long? now = null, string? leave = null)
    {
        var live = Live(lists);
        if (listId > 0 && Pending(live)?.Id == listId)
            return items.Where(i => now is long at ? ShownInPending(i, live, at, leave) : InPending(i, live)).ToList();
        return items.Where(i => i.Tab == Tab.TASKS && i.DeletedAt == null && HomeIdOf(i, live) == listId).ToList();
    }

    /// <summary>
    /// One snapshot for a page that shows several lists at once. References share the actual Item, and
    /// the pending leave rule is the same one used by Members. Never retain this across data refreshes.
    /// </summary>
    public static Dictionary<long, List<Item>> IndexMembers(IEnumerable<Item> items, IEnumerable<TaskList>? lists,
        long now, string? leave = null)
    {
        var live = Live(lists);
        var pending = Pending(live);
        var result = live.Select(l => l.Id).Append(UngroupedId).Distinct().ToDictionary(id => id, _ => new List<Item>());
        foreach (var item in items)
        {
            if (item.Tab != Tab.TASKS || item.DeletedAt != null) continue;
            result[HomeIdOf(item, live) ?? UngroupedId].Add(item);
            if (pending != null && ShownInPending(item, live, now, leave)) result[pending.Id].Add(item);
        }
        return result;
    }

    /// <summary>Same per-ID ordering as Android compareTaskListVersions; deletion wins a tie.</summary>
    public static int Compare(TaskList a, TaskList b)
    {
        int c = a.UpdatedAt.CompareTo(b.UpdatedAt);
        if (c != 0) return c;
        c = (a.DeletedAt != null).CompareTo(b.DeletedAt != null);
        if (c != 0) return c;
        c = (a.DeletedAt ?? 0).CompareTo(b.DeletedAt ?? 0);
        if (c != 0) return c;
        c = StringComparer.Ordinal.Compare(a.Name, b.Name);
        if (c != 0) return c;
        c = StringComparer.Ordinal.Compare(a.Icon ?? "", b.Icon ?? "");
        if (c != 0) return c;
        c = a.Pinned.CompareTo(b.Pinned);
        if (c != 0) return c;
        c = a.CreatedAt.CompareTo(b.CreatedAt);
        if (c != 0) return c;
        // 2.32: the list type, its last applied reset and its colour settle an otherwise equal pair the same way on every device.
        c = (a.LastResetAt ?? 0).CompareTo(b.LastResetAt ?? 0);
        if (c != 0) return c;
        c = StringComparer.Ordinal.Compare(a.Type ?? "", b.Type ?? "");
        if (c != 0) return c;
        c = (a.CycleFrom ?? 0).CompareTo(b.CycleFrom ?? 0);
        if (c != 0) return c;
        c = StringComparer.Ordinal.Compare(a.Color ?? "", b.Color ?? "");
        // 2.44: the list it is inside settles an otherwise equal pair the same way on every device.
        return c != 0 ? c : (a.ParentId ?? 0).CompareTo(b.ParentId ?? 0);
    }

    public static List<TaskList> Merge(IEnumerable<TaskList>? local, IEnumerable<TaskList>? incoming)
    {
        var result = new Dictionary<long, TaskList>();
        foreach (var raw in (local ?? Array.Empty<TaskList>()).Concat(incoming ?? Array.Empty<TaskList>()))
        {
            if (raw == null || raw.Id <= 0) continue;
            var list = Heal(raw);
            if (!result.TryGetValue(list.Id, out var old) || Compare(list, old) > 0) result[list.Id] = list;
        }
        return result.Values.ToList();
    }

    public static bool HasNewer(IEnumerable<TaskList>? local, IEnumerable<TaskList>? remote)
    {
        var byId = Merge(Array.Empty<TaskList>(), remote).ToDictionary(l => l.Id);
        return Merge(Array.Empty<TaskList>(), local).Any(l =>
            !byId.TryGetValue(l.Id, out var old) || Compare(l, old) > 0);
    }

    /// <summary>The standing list for a task added without a list (approved 12 Dec 2026). Its id comes from the
    /// name, like every seeded list, so the PC and the phone arrive at one list.</summary>
    public const string PendingName = "Today's Pending";
    public static long PendingId => SeedId(PendingName);

    public static TaskList? Pending(IEnumerable<TaskList>? lists)
    {
        var live = Live(lists);
        return live.FirstOrDefault(l => l.Id == PendingId) ?? Named(live, PendingName);
    }

    public static bool IsPending(TaskList? list, IEnumerable<TaskList>? lists) => list != null && Pending(lists)?.Id == list.Id;

    /// <summary>Settings with a live Today's Pending. A deleted one is revived, never duplicated under a new id.</summary>
    public static AppSettings EnsurePending(AppSettings settings, long now)
    {
        if (Pending(settings.TaskLists) != null) return settings;
        var old = settings.TaskLists.FirstOrDefault(l => l.Id == PendingId);
        long stamp = Math.Max(now, old == null ? 0 : old.UpdatedAt + 1);
        var list = (old ?? new TaskList { Id = PendingId, CreatedAt = now }) with
        { Name = PendingName, Pinned = true, DeletedAt = null, UpdatedAt = stamp };
        return Mirror(settings with { TaskLists = Merge(settings.TaskLists, new[] { list }) });
    }

    public static AppSettings Mirror(AppSettings settings) => settings with
    {
        TasksGroups = Live(settings.TaskLists).OrderBy(l => Key(l.Name), StringComparer.Ordinal)
            .Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
    };

    public static long SeedId(string name)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in Encoding.UTF8.GetBytes(Key(name))) hash = unchecked((hash ^ b) * 1099511628211UL);
        return (long)((0x7DUL << 56) | (hash & 0x00FFFFFFFFFFFFFFUL));
    }

    /// <summary>
    /// Non-destructive migration: configured groups seed a legacy profile with no list records.
    /// Once canonical records exist they are authoritative; stale group names must not recreate
    /// renamed or deleted lists. An unstamped legacy task can still introduce a new group.
    /// Missing metadata NEVER clears an explicit listId: items/settings can arrive separately.
    /// </summary>
    public static void Normalize(RemindlyData data, long now)
    {
        var settings = data.Settings;
        var lists = Merge(settings.TaskLists, data.TaskLists);
        IEnumerable<string> configured = lists.Count == 0
            ? (settings.TasksGroups ?? new()).Concat(data.TasksGroups ?? new()) : Array.Empty<string>();
        var groups = configured.Concat(data.Items
            .Where(i => i.Tab == Tab.TASKS && i.DeletedAt == null && i.ListId == null)
            .Select(i => i.Group ?? ""));
        foreach (var name in groups.Where(StoredName).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Named(lists, name) != null || lists.Any(l => l.DeletedAt != null && Key(l.Name) == Key(name))) continue;
            long id = SeedId(name);
            if (lists.Any(l => l.Id == id)) continue;
            lists.Add(new TaskList { Id = id, Name = name, CreatedAt = now, UpdatedAt = now,
                Icon = settings.GroupIcons?.FirstOrDefault(p => Key(p.Key) == Key(name)).Value });
        }
        data.Items = data.Items.Select(i => i.Tab == Tab.TASKS && i.DeletedAt == null && i.ListId == null &&
            Named(lists, i.Group) is TaskList list ? i with { ListId = list.Id, Group = list.Name } : i).ToList();
        data.Settings = Mirror(settings with { TaskLists = lists });
        data.TaskLists = null;
        data.TasksGroups = null;
    }
}
