namespace Remindly.Core;

/// <summary>Desktop-only navigation; never serialized or sent to Firestore.</summary>
public readonly record struct TaskLocation(long? ListId, string QuickView = "ALL")
{
    public static TaskLocation Lists => new(null);
    public static TaskLocation AllTasks => new(-1);
    public bool IsOverview => ListId == null && QuickView == "ALL";
    public bool IsInsideList => ListId is >= 0 && QuickView == "ALL";
    public bool IsAllTasks => ListId == -1 && QuickView == "ALL";
    public bool ShowRootTabs => !IsInsideList;
    public bool ShowNewList => IsOverview;
    public bool ShowTaskControls => !IsOverview;
}

public sealed record TaskPageMemory(string Search = "", bool Done = false,
    double Vertical = 0, double Horizontal = 0, string Draft = "", long? Destination = null);

/// <summary>Round 6 appearance preference, stored on this PC only. Keyboard access always reveals the actions.</summary>
public static class ActionIconModes
{
    public const string Always = "ALWAYS", OnHover = "ON_HOVER", Default = Always;
    public static string Normalize(string? code) =>
        string.Equals(code?.Trim(), OnHover, StringComparison.OrdinalIgnoreCase) ? OnHover : Always;
    public static bool Show(string? design, string? preference, bool pointerOver, bool keyboardFocusWithin) =>
        !Designs.ButtonsLeft(design) || Normalize(preference) == Always || pointerOver || keyboardFocusWithin;
}

/// <summary>Back restores the originating view, including a filtered All tasks view.</summary>
public sealed class TaskNavigationState
{
    private readonly Dictionary<TaskLocation, TaskPageMemory> _pages = new();
    private readonly Stack<TaskLocation> _history = new();
    public TaskLocation Current { get; private set; } = TaskLocation.Lists;
    public TaskLocation BackTarget => _history.TryPeek(out var location) ? location : TaskLocation.Lists;
    public TaskPageMemory Memory => _pages.GetValueOrDefault(Current) ?? new();
    public void Remember(TaskPageMemory memory) => _pages[Current] = memory;

    /// <summary>An independent in-memory snapshot, including every draft and Back destination, for command Undo.</summary>
    public TaskNavigationState Copy()
    {
        var copy = new TaskNavigationState { Current = Current };
        foreach (var (location, memory) in _pages) copy._pages[location] = memory;
        foreach (var location in _history.Reverse()) copy._history.Push(location);
        return copy;
    }

    public TaskPageMemory Go(TaskLocation target, TaskPageMemory memory)
    {
        Remember(memory);
        if (target != Current) { _history.Push(Current); Current = target; }
        return Memory;
    }

    /// <summary>A page opened forward starts without a search; Back returns to the search left behind.</summary>
    public TaskPageMemory GoWithoutSearch(TaskLocation target, TaskPageMemory memory)
    {
        if (target == Current)
        {
            var here = memory.Search.Length == 0 ? memory : memory with { Search = "", Vertical = 0, Horizontal = 0 };
            Remember(here);
            return here;
        }
        var next = Go(target, memory) with { Search = "" };
        Remember(next);
        return next;
    }

    public TaskPageMemory Back(TaskPageMemory memory)
    {
        Remember(memory);
        Current = _history.TryPop(out var target) ? target : TaskLocation.Lists;
        return Memory;
    }
}

public static class TaskWorkspaceRules
{
    public static bool CanQuickAdd(string title, TaskLocation location, long? destination, IEnumerable<long> liveListIds)
    {
        if (string.IsNullOrWhiteSpace(title) || location.IsOverview) return false;
        var id = location.IsInsideList ? location.ListId : destination;
        return id == 0 || (id is > 0 && liveListIds.Contains(id.Value));
    }

    public static long? QuickAddTarget(string title, TaskLocation location, long? destination, IEnumerable<long> liveListIds, long pendingId)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        if (location.IsInsideList) return location.ListId == 0 || liveListIds.Contains(location.ListId!.Value) ? location.ListId : null;
        if (destination == null || location.IsOverview) return pendingId;
        return destination == 0 || liveListIds.Contains(destination.Value) ? destination : null;
    }

    public static string SearchHint(TaskLocation location, string listName) => location.IsOverview
        ? "Search lists" : location.IsInsideList ? "Search in " + listName : "Search all tasks";
    public static string EmptyTitle(bool searching, bool done) => searching ? "No matching tasks"
        : done ? "No completed tasks here" : "No active tasks here";
    public const string RowSnooze = "SNOOZE", RowDelete = "DELETE", RowMore = "MORE";
    public static IReadOnlyList<string> RowActions(bool done, bool hasDue, bool countingDown) =>
        countingDown ? Array.Empty<string>() : !done && hasDue ? new[] { RowSnooze, RowDelete, RowMore } : new[] { RowDelete, RowMore };
    public const string MenuDone = "DONE", MenuActive = "ACTIVE", MenuToday = "TODAY", MenuLink = "LINK";
    public static IReadOnlyList<string> TaskMenuActions(bool done, bool hasDue, bool hasLink, bool countingDown = false, bool shownAsToday = false)
    {
        if (countingDown) return Array.Empty<string>();
        var actions = new List<string> { done ? MenuActive : MenuDone };
        if (!done && hasDue) actions.Add(RowSnooze);
        if (!done && !shownAsToday) actions.Add(MenuToday);
        if (hasLink) actions.Add(MenuLink);
        actions.Add(RowDelete);
        return actions;
    }
    public const string PopupSave = "SAVE", PopupCancel = "CANCEL", PopupExtra = "EXTRA";
    public static IReadOnlyList<string> PopupOrder(bool buttonsLeft) => buttonsLeft
        ? new[] { PopupSave, PopupCancel, PopupExtra } : new[] { PopupExtra, PopupCancel, PopupSave };
    public static bool ListNameEditable(TaskList? list, IEnumerable<TaskList> lists) =>
        list is { DeletedAt: null } && !TaskLists.IsPending(list, lists);
}
