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

    /// <summary>
    /// Hidden icons retain their place and keyboard access in the view. Designs B, C and D keep their existing
    /// visibility regardless of the preference selected for Fluent.
    /// </summary>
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
    public TaskNavigationState Copy()
    {
        var copy = new TaskNavigationState { Current = Current };
        foreach (var pair in _pages) copy._pages.Add(pair.Key, pair.Value);
        foreach (var location in _history.Reverse()) copy._history.Push(location);
        return copy;
    }

    public TaskPageMemory Go(TaskLocation target, TaskPageMemory memory)
    {
        Remember(memory);
        if (target != Current) { _history.Push(Current); Current = target; }
        return Memory;
    }

    /// <summary>
    /// Design A (round 3, step 4): one search looks through every list, so a page opened by moving forward starts
    /// without a search of its own - otherwise opening a found list would show search results again. Back still
    /// returns to the page left behind, its search included.
    /// </summary>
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
    public static bool CanQuickAdd(string title, TaskLocation location, long? destination,
        IEnumerable<long> liveListIds)
    {
        if (string.IsNullOrWhiteSpace(title) || location.IsOverview) return false;
        var id = location.IsInsideList ? location.ListId : destination;
        return id == 0 || (id is > 0 && liveListIds.Contains(id.Value));
    }

    /// <summary>Where a quick-added task goes: the open list, the list chosen in All tasks, or Today's Pending
    /// when no list is chosen (overview included). Null means it cannot be added.</summary>
    public static long? QuickAddTarget(string title, TaskLocation location, long? destination,
        IEnumerable<long> liveListIds, long pendingId)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        if (location.IsInsideList)
            return location.ListId == 0 || liveListIds.Contains(location.ListId!.Value) ? location.ListId : null;
        if (destination == null || location.IsOverview) return pendingId;
        return destination == 0 || liveListIds.Contains(destination.Value) ? destination : null;
    }

    public static string SearchHint(TaskLocation location, string listName) => location.IsOverview
        ? "Search lists" : location.IsInsideList ? "Search in " + listName : "Search all tasks";

    public static string EmptyTitle(bool searching, bool done) => searching ? "No matching tasks"
        : done ? "No completed tasks here" : "No active tasks here";

    public const string RowSnooze = "SNOOZE", RowDelete = "DELETE", RowMore = "MORE";

    /// <summary>
    /// The buttons beside a task's name, left to right (round 3). While the Move-to-Done countdown runs there are
    /// none: Undo takes their place on the row. Snooze is for an active task with a date.
    /// </summary>
    public static IReadOnlyList<string> RowActions(bool done, bool hasDue, bool countingDown) =>
        countingDown ? Array.Empty<string>()
        : !done && hasDue ? new[] { RowSnooze, RowDelete, RowMore }
        : new[] { RowDelete, RowMore };

    public const string MenuDone = "DONE", MenuActive = "ACTIVE", MenuToday = "TODAY", MenuLink = "LINK";

    /// <summary>
    /// Round 6 task icons in reading order. Done and Back to Active share the first position; Delete stays last.
    /// A done task has no scheduling actions. While Moving to Done counts down, Undo owns the row and its menu.
    /// </summary>
    /// <param name="shownAsToday">2.38: inside Today's Pending every card already reads today, so there is no Move to today.</param>
    public static IReadOnlyList<string> TaskMenuActions(bool done, bool hasDue, bool hasLink, bool countingDown = false,
        bool shownAsToday = false)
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

    /// <summary>
    /// Popup buttons, left to right. Round 3: all on the left as Save · Cancel · Delete (Delete and any other extra
    /// action last). The earlier layout keeps them on the right as extras · Cancel · Save.
    /// </summary>
    public static IReadOnlyList<string> PopupOrder(bool buttonsLeft) => buttonsLeft
        ? new[] { PopupSave, PopupCancel, PopupExtra } : new[] { PopupExtra, PopupCancel, PopupSave };

    /// <summary>A list's name opens its editor when clicked. Unsorted has no record and Today's Pending keeps its name.</summary>
    public static bool ListNameEditable(TaskList? list, IEnumerable<TaskList> lists) =>
        list is { DeletedAt: null } && !TaskLists.IsPending(list, lists);
}
