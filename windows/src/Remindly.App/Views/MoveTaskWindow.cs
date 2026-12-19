using System.Windows;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// 2.42 (round 8, screen 6): Move a task to another list. A task lives in one list, or in Un-grouped without one;
/// Today's Pending is not offered, because it only shows references. A reference the task has stays with it.
/// </summary>
public sealed class MoveTaskWindow : EditorWindow
{
    private readonly Item _task;
    /// <summary>The list the popup opened with (0 = Un-grouped).</summary>
    private readonly long _openedHome;
    private readonly List<(long Id, RadioButton Button)> _choices = new();

    public static void Open(Item item)
    {
        var current = AppState.Current.Item(item.Id);
        if (current == null || current.DeletedAt != null || current.Tab != Tab.TASKS)
        { App.Current.Main.Snack("This task is no longer available."); return; }
        new MoveTaskWindow(current).Open();
    }

    private MoveTaskWindow(Item task) : base($"Move “{task.Title}”", 480)
    {
        _task = task;
        var state = AppState.Current;
        var lists = state.Settings.TaskLists;
        long here = _openedHome = TaskLists.HomeIdOf(task, lists) ?? TaskLists.UngroupedId;
        bool referenced = TaskLists.InPending(task, lists);
        Form.Children.Add(Ui.Sub(referenced
            ? $"A task lives in one list. It is also in {TaskLists.PendingName}: it stays there and shows its new list."
            : "A task lives in one list. Choose the list it moves to."));
        string group = Guid.NewGuid().ToString("N");
        // 2.43: the lists as a tree, one step to the right for each level. A long tree scrolls inside the popup.
        var options = new StackPanel();
        void Choice(long id, string label, int depth = 0)
        {
            var radio = new RadioButton
            {
                GroupName = group, IsChecked = id == here, Margin = new Thickness(Math.Min(depth, 8) * 22, 6, 0, 0),
                Content = id == here ? label + "  ·  it is here now" : label,
            };
            _choices.Add((id, WorkspaceUi.Identify(radio, $"move-task-to-{id}", "Move to " + label)));
            options.Children.Add(radio);
        }
        Choice(TaskLists.UngroupedId, TaskLists.UngroupedName);
        foreach (var (list, depth) in TaskTree.Of(lists).Flat())
            Choice(list.Id, (list.Icon == null ? "" : list.Icon + " ") + list.Name + (TaskListCycle.IsRecursive(list) ? "  ↻" : ""), depth);
        var scroll = Ui.Scroll(options);
        scroll.MaxHeight = 420;
        Form.Children.Add(scroll);
        AddButtons("Move");
        WorkspaceUi.Identify(this, "move-task-window", "Move task");
    }

    protected override bool Save()
    {
        var state = AppState.Current;
        var latest = state.Item(_task.Id);
        if (latest == null || latest.DeletedAt != null || latest.UpdatedAt != _task.UpdatedAt)
        { ShowWarning("This task changed or was removed meanwhile. Close this window and try again."); return false; }
        var lists = state.Settings.TaskLists;
        long target = _choices.FirstOrDefault(c => c.Button.IsChecked == true).Id;
        // Compared with the list this popup opened with: a list that arrives while it is open must not turn an
        // unchanged choice into a move to Un-grouped.
        if (!TaskLists.MoveChosen(_openedHome, target)) return true;   // nothing to move
        TaskList? list = null;
        if (target > 0)
        {
            list = TaskLists.Live(lists).FirstOrDefault(l => l.Id == target);
            if (list == null) { ShowWarning("That list is no longer available. Choose another list."); return false; }
        }
        var moved = TaskLists.MoveTo(latest, list, lists);
        // In a Recursive list the list is the repeat (2.32): the task's own Repeat is switched off, after asking.
        if (TaskListCycle.IsRecursive(list) && moved.RepeatMode != "OFF")
        {
            if (!Ui.Confirm($"\"{list!.Name}\" is a Recursive list, so the list is the repeat. This task's own Repeat will be switched off. Continue?"))
                return false;
            moved = moved with { RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 };
        }
        state.Upsert(moved);
        string name = list == null ? TaskLists.UngroupedName : TaskTree.Of(lists).PathText(list.Id);
        App.Current.Main.Snack(moved.InPending == true ? $"Moved to {name}. It is still in {TaskLists.PendingName}." : $"Moved to {name}",
            () => state.Upsert(latest));
        return true;
    }
}
