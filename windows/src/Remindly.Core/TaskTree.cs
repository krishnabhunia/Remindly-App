namespace Remindly.Core;

/// <summary>
/// Lists inside lists (2.43, round 8 part 2). Every task list may name a parent list; a list without one is at the
/// top level. Any number of levels. Today's Pending holds references and Un-grouped has no record, so neither can be
/// put inside a list or hold one. The tree is read from the live lists each time: a parent that is deleted, missing or
/// part of a loop (two devices moved lists into each other) simply leaves its list at the top level, and nothing is
/// rewritten until the user moves a list.
/// </summary>
public sealed class TaskTree
{
    public const string LevelsAny = "ANY", LevelsThree = "THREE";
    public const string Separator = " › ";
    public const string TopLevelName = "Top level";

    public static string NormalizeLevels(string? code) =>
        string.Equals(code?.Trim(), LevelsThree, StringComparison.OrdinalIgnoreCase) ? LevelsThree : LevelsAny;

    /// <summary>The most levels a branch may have, or null for any number.</summary>
    public static int? MaxLevels(string? code) => NormalizeLevels(code) == LevelsThree ? 3 : null;

    private readonly Dictionary<long, TaskList> _byId;
    private readonly Dictionary<long, long> _parent = new();
    private readonly Dictionary<long, List<TaskList>> _children = new();
    private readonly long? _pendingId;

    private TaskTree(IEnumerable<TaskList>? lists)
    {
        var live = TaskLists.Live(lists);
        _pendingId = TaskLists.Pending(live)?.Id;
        _byId = new Dictionary<long, TaskList>();
        foreach (var list in live) _byId[list.Id] = list;
        foreach (var list in _byId.Values)
        {
            long parent = Effective(list);
            if (parent == 0) continue;
            _parent[list.Id] = parent;
            if (!_children.TryGetValue(parent, out var kids)) _children[parent] = kids = new List<TaskList>();
            kids.Add(list);
        }
    }

    public static TaskTree Of(IEnumerable<TaskList>? lists) => new(lists);

    private bool CanNest(TaskList list) => list.Id != _pendingId;

    /// <summary>The parent that counts: a live list other than Today's Pending, and never one that closes a loop.</summary>
    private long Effective(TaskList list)
    {
        if (list.ParentId is not long raw || raw <= 0 || raw == list.Id || !CanNest(list)) return 0;
        if (!_byId.TryGetValue(raw, out var parent) || !CanNest(parent)) return 0;
        // Walk up the stored parents. Coming back to this list means it is on a loop: it stays at the top level.
        long at = raw;
        for (int step = 0; step <= _byId.Count; step++)
        {
            if (!_byId.TryGetValue(at, out var up) || up.ParentId is not long next || next <= 0) return raw;
            if (next == list.Id) return 0;
            at = next;
        }
        return raw;   // a loop further up that this list is not part of: its own parent still counts
    }

    public TaskList? Find(long id) => _byId.TryGetValue(id, out var list) ? list : null;

    /// <summary>The list this one is inside, or null at the top level.</summary>
    public TaskList? ParentOf(long id) => _parent.TryGetValue(id, out var parent) ? Find(parent) : null;

    /// <summary>The lists directly inside (0 = the top level), by name. Today's Pending is a top-level list.</summary>
    public List<TaskList> Children(long parentId)
    {
        IEnumerable<TaskList> lists = parentId == 0
            ? _byId.Values.Where(l => !_parent.ContainsKey(l.Id))
            : _children.TryGetValue(parentId, out var kids) ? kids : Enumerable.Empty<TaskList>();
        return lists.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Id).ToList();
    }

    public bool HasChildren(long id) => _children.ContainsKey(id);

    /// <summary>From the top level down to the list itself.</summary>
    public List<TaskList> Path(long id)
    {
        var path = new List<TaskList>();
        for (var at = Find(id); at != null && path.Count <= _byId.Count; at = ParentOf(at.Id)) path.Insert(0, at);
        return path;
    }

    /// <summary>"Home › Kitchen › Fridge".</summary>
    public string PathText(long id) => string.Join(Separator, Path(id).Select(l => l.Name));

    /// <summary>The lists this one is inside, as "Home › Kitchen"; empty at the top level.</summary>
    public string InsideText(long id) => string.Join(Separator, Path(id).SkipLast(1).Select(l => l.Name));

    /// <summary>0 at the top level, 1 inside a top-level list, and so on.</summary>
    public int Depth(long id) => Math.Max(0, Path(id).Count - 1);

    /// <summary>Every list inside, at any level, in tree order.</summary>
    public List<TaskList> Descendants(long id)
    {
        var all = new List<TaskList>();
        void Walk(long parent)
        {
            foreach (var kid in Children(parent)) { all.Add(kid); Walk(kid.Id); }
        }
        if (id != 0) Walk(id);
        return all;
    }

    /// <summary>Levels of the branch that starts at this list: 1 for a list with nothing inside.</summary>
    public int Height(long id) => 1 + (Children(id) is { Count: > 0 } kids ? kids.Max(k => Height(k.Id)) : 0);

    public bool IsUnder(long id, long ancestorId)
    {
        for (var at = ParentOf(id); at != null; at = ParentOf(at.Id)) if (at.Id == ancestorId) return true;
        return false;
    }

    /// <summary>Every live list with its depth, in tree order: a parent, then everything inside it.</summary>
    public List<(TaskList List, int Depth)> Flat(bool withPending = false)
    {
        var rows = new List<(TaskList, int)>();
        void Walk(long parent, int depth)
        {
            foreach (var kid in Children(parent))
            {
                if (!withPending && kid.Id == _pendingId) continue;
                rows.Add((kid, depth));
                Walk(kid.Id, depth + 1);
            }
        }
        Walk(0, 0);
        return rows;
    }

    /// <summary>
    /// Why the list cannot go there (<paramref name="targetId"/> 0 = the top level), or null when it can. A list
    /// cannot go inside itself or a list under it; Today's Pending cannot be moved or hold a list.
    /// </summary>
    public string? MoveProblem(long listId, long targetId, string? levels = null)
    {
        var list = Find(listId);
        if (list == null) return "This list is no longer available.";
        if (!CanNest(list)) return $"{TaskLists.PendingName} always stays at the top level.";
        if (targetId == 0) return null;
        var target = Find(targetId);
        if (target == null) return "That list is no longer available.";
        if (!CanNest(target)) return $"{TaskLists.PendingName} shows references and cannot hold a list.";
        if (targetId == listId || IsUnder(targetId, listId)) return "A list cannot go inside itself or a list under it.";
        if (MaxLevels(levels) is int max && Depth(targetId) + 1 + Height(listId) > max)
            return $"That would make more than {max} levels. Settings › Tasks & lists allows any number.";
        return null;
    }

    /// <summary>Why a new list cannot be made inside this one, or null when it can.</summary>
    public string? NewInsideProblem(long parentId, string? levels = null)
    {
        if (parentId == 0) return null;
        var parent = Find(parentId);
        if (parent == null) return "That list is no longer available.";
        if (!CanNest(parent)) return $"{TaskLists.PendingName} shows references and cannot hold a list.";
        if (MaxLevels(levels) is int max && Depth(parentId) + 2 > max)
            return $"That would make more than {max} levels. Settings › Tasks & lists allows any number.";
        return null;
    }

    /// <summary>The list in its new place (0 = the top level). Everything inside it moves with it, because only this record changes.</summary>
    public static TaskList Move(TaskList list, long targetId, long now) => list with
    {
        ParentId = targetId > 0 ? targetId : null,
        UpdatedAt = Math.Max(now, list.UpdatedAt == long.MaxValue ? list.UpdatedAt : list.UpdatedAt + 1),
    };

    public static string MovedMessage(string name, string? intoPath, int inside) =>
        (string.IsNullOrEmpty(intoPath) ? $"Moved the list {name} to the top level." : $"Moved the list {name} into {intoPath}.") +
        (inside > 0 ? " Everything inside it moved with it." : "");

    /// <summary>"2 lists inside · 7 tasks in all" for a list that holds lists; empty for one that does not.</summary>
    public static string InsideSummary(int lists, int tasksInAll) => lists <= 0 ? ""
        : $"{(lists == 1 ? "1 list" : lists + " lists")} inside · {(tasksInAll == 1 ? "1 task" : tasksInAll + " tasks")} in all";

    /// <summary>The line under an open list's name: "Normal list · 1 list inside · 4 tasks here".</summary>
    public static string OpenSummary(bool recursive, int lists, int tasksHere) =>
        $"{(recursive ? "Recursive" : "Normal")} list · {(lists == 1 ? "1 list" : lists + " lists")} inside · " +
        $"{(tasksHere == 1 ? "1 task" : tasksHere + " tasks")} here";
}
