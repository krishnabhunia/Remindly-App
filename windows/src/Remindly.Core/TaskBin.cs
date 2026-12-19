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
