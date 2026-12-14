using System.Text;

namespace Remindly.Core;

/// <summary>Task-list wire and membership rules; never mix TASKS with SHOP lists.</summary>
public static class TaskLists
{
    public const long UnsortedId = 0;
    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) &&
        !string.Equals(name.Trim(), "Unsorted", StringComparison.OrdinalIgnoreCase);
    private static string Key(string name) => name.Trim().ToLowerInvariant();

    public static TaskList Heal(TaskList list) => list with
    {
        Name = (list.Name ?? "").Trim(),
        Icon = string.IsNullOrWhiteSpace(list.Icon) ? null : list.Icon.Trim(),
        Type = TaskListCycle.IsRecursive(list) ? TaskListCycle.Recursive : null,
        Color = TaskListCycle.CleanColor(list.Color),
        CreatedAt = Math.Max(0, list.CreatedAt),
        UpdatedAt = Math.Max(0, Math.Max(list.UpdatedAt, list.DeletedAt ?? 0)),
    };

    public static List<TaskList> Live(IEnumerable<TaskList>? lists) => (lists ?? Array.Empty<TaskList>())
        .Where(l => l != null && l.Id > 0 && l.DeletedAt == null && ValidName(l.Name)).ToList();

    public static TaskList? Named(IEnumerable<TaskList>? lists, string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Live(lists).FirstOrDefault(l => Key(l.Name) == Key(name));

    public static long? ListIdOf(Item item, IEnumerable<TaskList>? lists)
    {
        if (item.Tab != Tab.TASKS) return null;
        if (item.ListId is long id) return Live(lists).FirstOrDefault(l => l.Id == id)?.Id;
        return Named(lists, item.Group)?.Id;
    }

    /// <summary>
    /// Where a task is shown (2.36, approved 15 Dec 2026): its own list, and a task without a list in Today's Pending —
    /// there is no Unsorted list any more. This is a rule for showing and counting only: the task itself is not
    /// rewritten, so nothing new syncs. Null only while Today's Pending does not exist yet (<see cref="NeedsPending"/>).
    /// </summary>
    public static long? HomeIdOf(Item item, IEnumerable<TaskList>? lists)
    {
        if (item.Tab != Tab.TASKS) return null;
        return ListIdOf(item, lists) ?? Pending(lists)?.Id;
    }

    /// <summary>True when a live task has no list and Today's Pending has not been created: it must be, to show that task.</summary>
    public static bool NeedsPending(IEnumerable<Item> items, IEnumerable<TaskList>? lists) =>
        Pending(lists) == null && items.Any(i => i.Tab == Tab.TASKS && i.DeletedAt == null && ListIdOf(i, lists) == null);

    public static List<Item> Members(IEnumerable<Item> items, long listId, IEnumerable<TaskList>? lists) =>
        items.Where(i => i.Tab == Tab.TASKS && i.DeletedAt == null &&
            (HomeIdOf(i, lists) ?? UnsortedId) == listId).ToList();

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
        return c != 0 ? c : StringComparer.Ordinal.Compare(a.Color ?? "", b.Color ?? "");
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
        foreach (var name in groups.Where(ValidName).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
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
