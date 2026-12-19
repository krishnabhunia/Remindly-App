using System.Globalization;

namespace Remindly.Core;

/// <summary>
/// The Bin's rules for task lists (round 3, step 5). A deleted list goes to the Bin together with its tasks and
/// stays 30 days, like a deleted task; restoring the list brings those tasks back with it. The list record is a
/// tombstone that syncs, so the phone sees the same deletion and the same restore.
/// </summary>
public static class TaskBin
{
    public const string All = "ALL", Tasks = "TASKS", Lists = "LISTS", Other = "OTHER";

    public static readonly IReadOnlyList<(string Code, string Label)> Filters = new[]
    { (All, "All"), (Tasks, "Tasks"), (Lists, "Lists"), (Other, "Other") };

    /// <summary>Deleted lists still shown in the Bin: deleted in the last 30 days and not deleted for good here.</summary>
    public static List<TaskList> DeletedLists(IEnumerable<TaskList>? lists, IEnumerable<long>? hidden, long now)
    {
        var gone = (hidden ?? Array.Empty<long>()).ToHashSet();
        long cutoff = ItemRules.PurgeCutoff(now);
        return (lists ?? Array.Empty<TaskList>())
            .Where(l => l != null && l.Id > 0 && l.Id != TaskLists.PendingId && l.DeletedAt is long at && at >= cutoff &&
                        !gone.Contains(l.Id) && TaskLists.StoredName(l.Name))
            .OrderByDescending(l => l.DeletedAt).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ───────────── Lists inside lists (2.44): a deleted list takes everything inside it to the Bin ─────────────

    /// <summary>
    /// The lists that went to the Bin inside this one: under it in the tree and deleted in the same moment. A list
    /// inside that was deleted earlier, on its own, has another moment and keeps its own row in the Bin.
    /// </summary>
    public static List<TaskList> DeletedInside(TaskList root, IEnumerable<TaskList>? lists)
    {
        var found = new List<TaskList>();
        if (root.DeletedAt is not long at) return found;
        var all = (lists ?? Array.Empty<TaskList>()).Where(l => l != null && l.Id > 0 && l.Id != root.Id && l.DeletedAt == at).ToList();
        var under = new HashSet<long> { root.Id };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var list in all)
                if (list.ParentId is long parent && under.Contains(parent) && under.Add(list.Id)) { found.Add(list); grew = true; }
        }
        return found;
    }

    /// <summary>True when the deleted list is shown inside another deleted list's row, not as a row of its own.</summary>
    public static bool WentWithParent(TaskList list, IEnumerable<TaskList>? lists) =>
        list.DeletedAt is long at && list.ParentId is long parent && parent != list.Id &&
        (lists ?? Array.Empty<TaskList>()).Any(l => l != null && l.Id == parent && l.DeletedAt == at);

    /// <summary>The rows of the Bin: deleted lists that did not go there inside another deleted list.</summary>
    public static List<TaskList> Rows(IEnumerable<TaskList>? lists, IEnumerable<long>? hidden, long now) =>
        DeletedLists(lists, hidden, now).Where(l => !WentWithParent(l, lists)).ToList();

    /// <summary>Every task that went to the Bin with this list or with a list inside it.</summary>
    public static List<Item> DeletedWithAll(TaskList root, IEnumerable<Item> items, IEnumerable<TaskList>? lists)
    {
        var all = items as IList<Item> ?? items.ToList();
        return DeletedInside(root, lists).Prepend(root).SelectMany(l => DeletedWith(l, all)).ToList();
    }

    /// <summary>
    /// The list, every list inside it and all their tasks as Bin records with one moment of deletion.
    /// <paramref name="members"/> gives the tasks that live in a list.
    /// </summary>
    public static (List<TaskList> Lists, List<Item> Tasks) DeleteTree(TaskList list, IEnumerable<TaskList>? lists, Func<TaskList, IEnumerable<Item>> members, long now)
    {
        var branch = TaskTree.Of(lists).Descendants(list.Id).Prepend(list).ToList();
        long stamp = Math.Max(now, branch.Max(l => l.UpdatedAt == long.MaxValue ? l.UpdatedAt : l.UpdatedAt + 1));
        var gone = new List<TaskList>();
        var tasks = new List<Item>();
        foreach (var each in branch)
        {
            // A list inside keeps its parent, so Restore puts the whole branch back as it was.
            gone.Add(each with { DeletedAt = stamp, UpdatedAt = stamp });
            tasks.AddRange(members(each).Select(i => i with { ListId = each.Id, Group = each.Name, DeletedAt = stamp }));
        }
        return (gone, tasks);
    }

    /// <summary>The list back in use with every list and task that went to the Bin inside it. The first list is the one asked for.</summary>
    public static (List<TaskList> Lists, List<Item> Tasks) RestoreTree(TaskList deleted, IEnumerable<Item> items, IEnumerable<TaskList>? lists, long now)
    {
        var all = items as IList<Item> ?? items.ToList();
        var known = (lists ?? Array.Empty<TaskList>()).ToList();
        var back = new List<TaskList>();
        var tasks = new List<Item>();
        foreach (var each in DeletedInside(deleted, known).Prepend(deleted).ToList())
        {
            // Names already given back in this restore count as taken, so no two lists end with one name.
            var restored = Restore(each, all, known.Where(l => back.All(b => b.Id != l.Id)).Concat(back), now);
            back.Add(restored.List);
            tasks.AddRange(restored.Tasks);
        }
        return (back, tasks);
    }

    public static string InsideWords(int lists, int tasks)
    {
        string l = lists == 1 ? "1 list" : lists + " lists", t = tasks == 1 ? "1 task" : tasks + " tasks";
        return lists > 0 && tasks > 0 ? $"{l} and {t}" : lists > 0 ? l : tasks > 0 ? t : "";
    }

    /// <summary>"List · 2 lists and 7 tasks inside".</summary>
    public static string ListKind(int lists, int tasks) => lists == 0 ? ListKind(tasks) : $"List · {InsideWords(lists, tasks)} inside";

    public static string DeleteQuestion(string name, int lists, int tasks) => lists == 0 ? DeleteQuestion(name, tasks)
        : $"Delete list \"{name}\"? The list and the {InsideWords(lists, tasks)} inside it go to the Bin for 30 days. This also syncs to Android.";

    public static string DeletedMessage(string name, int lists, int tasks) => lists == 0 ? DeletedMessage(name, tasks)
        : $"\"{name}\" and the {InsideWords(lists, tasks)} inside it moved to the Bin";

    /// <summary>The tasks that went to the Bin with this list: the same list and the same moment of deletion.</summary>
    public static List<Item> DeletedWith(TaskList list, IEnumerable<Item> items) => list.DeletedAt is not long at
        ? new List<Item>()
        : items.Where(i => i.Tab == Tab.TASKS && i.ListId == list.Id && i.DeletedAt == at).ToList();

    /// <summary>The list as a Bin record and its tasks stamped with the same moment, ready to be stored.</summary>
    public static (TaskList List, List<Item> Tasks) Delete(TaskList list, IEnumerable<Item> members, long now)
    {
        long stamp = Math.Max(now, list.UpdatedAt == long.MaxValue ? list.UpdatedAt : list.UpdatedAt + 1);
        return (list with { DeletedAt = stamp, UpdatedAt = stamp },
            members.Select(i => i with { ListId = list.Id, Group = list.Name, DeletedAt = stamp }).ToList());
    }

    /// <summary>
    /// The list back in use, with the tasks that were deleted with it. When another list took its name meanwhile,
    /// the restored one gets "(restored)" after the name, so no two lists share a name.
    /// </summary>
    public static (TaskList List, List<Item> Tasks) Restore(TaskList deleted, IEnumerable<Item> items, IEnumerable<TaskList>? lists, long now)
    {
        var live = TaskLists.Live(lists).Where(l => l.Id != deleted.Id).Select(l => l.Name).ToList();
        string name = RestoreName(deleted.Name, live);
        long stamp = Math.Max(now, deleted.UpdatedAt == long.MaxValue ? deleted.UpdatedAt : deleted.UpdatedAt + 1);
        var list = deleted with { Name = name, DeletedAt = null, UpdatedAt = stamp };
        return (list, DeletedWith(deleted, items).Select(i => i with { DeletedAt = null, ListId = list.Id, Group = name }).ToList());
    }

    public static string RestoreName(string name, IEnumerable<string> liveNames)
    {
        var taken = new HashSet<string>(liveNames.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        name = name.Trim();
        if (!taken.Contains(name)) return name;
        for (int n = 1; ; n++)
        {
            string candidate = n == 1 ? $"{name} (restored)" : $"{name} (restored {n})";
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    /// <summary>Whole days before the record leaves the Bin for good; the last day counts as 1.</summary>
    public static int DaysLeft(long deletedAt, long now)
    {
        long left = deletedAt + ItemRules.BinKeepMs - now;
        return left <= 0 ? 0 : (int)Math.Min(30, (left + 86_399_999L) / 86_400_000L);
    }

    public static string LeftLabel(int days) => days <= 0 ? "Leaves the Bin today" : days == 1 ? "1 day left" : $"{days} days left";

    /// <summary>Days left that are shown as a warning (the last two weeks).</summary>
    public static bool LeavingSoon(int days) => days <= 14;

    public static string ListKind(int tasks) => tasks == 0 ? "List · no tasks" : tasks == 1 ? "List · 1 task" : $"List · {tasks} tasks";

    public static string ItemKind(Tab tab) => tab switch { Tab.LEARN => "Learning item", Tab.SHOP => "Buy item", _ => "Task" };

    public static string Subtitle(int count) => count == 0
        ? "Nothing in the Bin · deleted lists and tasks stay here for 30 days"
        : $"{count.ToString(CultureInfo.InvariantCulture)} in the Bin · deleted lists and tasks stay 30 days, then they are removed for good";

    /// <summary>Which filter a record answers to. A list's own tasks stay inside its row, so they are never counted alone.</summary>
    public static bool Shows(string filter, string kind) => filter == All || filter == kind;

    public static string DeleteQuestion(string name, int tasks) => tasks == 0
        ? $"Delete list \"{name}\"? It goes to the Bin for 30 days. This also syncs to Android."
        : $"Delete list \"{name}\"? The list and its {(tasks == 1 ? "1 task" : tasks + " tasks")} go to the Bin for 30 days. This also syncs to Android.";

    public static string DeletedMessage(string name, int tasks) => tasks == 0
        ? $"\"{name}\" moved to the Bin"
        : $"\"{name}\" and {(tasks == 1 ? "1 task" : tasks + " tasks")} moved to the Bin";
}
