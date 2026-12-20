using System.Windows;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// 2.43 (round 8, screen 6): Move a task to another list. A task lives in one list, or in Un-grouped without one;
/// Today's Pending is not offered, because it only shows references. A reference the task has stays with it.
/// </summary>
public sealed class MoveTaskWindow : EditorWindow
{
    private readonly Item _task;
    /// <summary>The list the popup opened with (0 = Un-grouped).</summary>
    private readonly long _openedHome;
    private readonly List<(long Id, RadioButton Button)> _choices = new();
    /// <summary>Round 9c: the selected tasks, when several are moved together; null for one task.</summary>
    private readonly List<Item>? _many;
    private const long NoHome = long.MinValue;

    /// <summary>Round 9c: move every selected task to one list. One task opens the usual popup.</summary>
    public static void OpenMany(IReadOnlyList<Item> items)
    {
        var state = AppState.Current;
        var live = items.Select(i => state.Item(i.Id)).Where(i => i is { DeletedAt: null, Tab: Tab.TASKS }).Select(i => i!).ToList();
        if (live.Count == 0) { App.Current.Main.Snack("These tasks are no longer available."); return; }
        if (live.Count == 1) { Open(live[0]); return; }
        new MoveTaskWindow(live).Open();
    }

    private MoveTaskWindow(List<Item> tasks) : base($"Move {CardSelection.Tasks(tasks.Count)}", 480)
    {
        _task = tasks[0];
        _many = tasks;
        var lists = AppState.Current.Settings.TaskLists;
        var homes = tasks.Select(t => TaskLists.HomeIdOf(t, lists) ?? TaskLists.UngroupedId).Distinct().ToList();
        // Tasks from one list start on that list; tasks from several lists start with nothing chosen.
        _openedHome = homes.Count == 1 ? homes[0] : NoHome;
        Form.Children.Add(Ui.Sub(tasks.Any(t => TaskLists.InPending(t, lists))
            ? $"A task lives in one list. Choose the list these tasks move to. A task that is also in {TaskLists.PendingName} stays there and shows its new list."
            : "A task lives in one list. Choose the list these tasks move to."));
        AddChoices(_openedHome, lists);
        AddButtons("Move");
        WorkspaceUi.Identify(this, "move-task-window", "Move tasks");
    }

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
        AddChoices(here, lists);
        AddButtons("Move");
        WorkspaceUi.Identify(this, "move-task-window", "Move task");
    }

    private void AddChoices(long here, List<TaskList> lists)
    {
        string group = Guid.NewGuid().ToString("N");
        // 2.44: the lists as a tree, one step to the right for each level. A long tree scrolls inside the popup.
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
    }

    private bool SaveMany()
    {
        var state = AppState.Current;
        var lists = state.Settings.TaskLists;
        if (!_choices.Any(c => c.Button.IsChecked == true)) { ShowWarning("Choose the list the tasks move to."); return false; }
        long target = _choices.First(c => c.Button.IsChecked == true).Id;
        TaskList? list = null;
        if (target > 0)
        {
            list = TaskLists.Live(lists).FirstOrDefault(l => l.Id == target);
            if (list == null) { ShowWarning("That list is no longer available. Choose another list."); return false; }
        }
        // Only the tasks that are not in that list already move; a task removed meanwhile is left out.
        var latest = _many!.Select(t => state.Item(t.Id)).Where(i => i is { DeletedAt: null, Tab: Tab.TASKS }).Select(i => i!)
            .Where(i => TaskLists.MoveChosen(TaskLists.HomeIdOf(i, lists) ?? TaskLists.UngroupedId, target)).ToList();
        if (latest.Count == 0) return true;
        var moved = latest.Select(i => TaskLists.MoveTo(i, list, lists)).ToList();
        if (TaskListCycle.IsRecursive(list) && moved.Any(m => m.RepeatMode != "OFF"))
        {
            if (!Ui.Confirm($"\"{list!.Name}\" is a Recursive list, so the list is the repeat. The tasks' own Repeat will be switched off. Continue?"))
                return false;
            moved = moved.Select(m => m.RepeatMode == "OFF" ? m : m with { RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 }).ToList();
        }
        state.UpsertMany(moved);
        string name = list == null ? TaskLists.UngroupedName : TaskTree.Of(lists).PathText(list.Id);
        App.Current.Main.Snack($"{CardSelection.Tasks(moved.Count)} moved to {name}", () => state.UpsertMany(latest));
        return true;
    }

    protected override bool Save()
    {
        if (_many != null) return SaveMany();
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
