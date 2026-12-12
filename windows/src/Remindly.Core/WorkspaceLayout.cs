namespace Remindly.Core;

/// <summary>
/// Where buttons sit (round-3 designs approved 12 Dec 2026, step 3). Design A lines every action up on the left;
/// B, C and D keep their places until their own designs are approved. Desktop only; nothing here is synced.
/// </summary>
public static class WorkspaceLayout
{
    public const string NewTask = "new-task", NewList = "new-list", Scope = "scope", Status = "status",
        Search = "search", Sort = "sort", Share = "share", EditList = "edit-list", ListMenu = "list-menu";

    /// <summary>True for the designs whose buttons line up on the left (design A).</summary>
    public static bool ButtonsLeft(string? design) => Designs.Normalize(design) == Designs.Fluent;

    /// <summary>
    /// The action bar under the title, left to right. New task always comes first; New list is offered on the
    /// overview only; Active / Done and Share need a task view.
    /// </summary>
    public static IReadOnlyList<string> ActionBar(bool tasksTab, TaskLocation location)
    {
        var bar = new List<string> { NewTask };
        if (tasksTab && location.ShowNewList) bar.Add(NewList);
        if (tasksTab && location.ShowRootTabs) bar.Add(Scope);
        if (!tasksTab || location.ShowTaskControls) bar.Add(Status);
        bar.Add(Search);
        if (tasksTab && location.IsOverview) bar.Add(Sort);
        if (!tasksTab || location.ShowTaskControls) bar.Add(Share);
        return bar;
    }

    /// <summary>
    /// Popup buttons in the order they are drawn. On the left: Save · Cancel · the rest (Delete last).
    /// Otherwise today's order: the rest · Cancel · Save.
    /// </summary>
    public static IReadOnlyList<string> PopupOrder(bool left, IEnumerable<string>? extras = null)
    {
        var rest = (extras ?? Array.Empty<string>()).ToList();
        var order = new List<string>();
        if (left) { order.Add("save"); order.Add("cancel"); order.AddRange(rest); }
        else { order.AddRange(rest); order.Add("cancel"); order.Add("save"); }
        return order;
    }

    /// <summary>
    /// A list's name opens Edit list when clicked. Unsorted has no list record and Today's Pending keeps its
    /// name, so neither has a name to edit.
    /// </summary>
    public static bool NameOpensEditor(TaskList? list, IEnumerable<TaskList>? lists) =>
        list != null && list.DeletedAt == null && !TaskLists.IsPending(list, lists);
}
