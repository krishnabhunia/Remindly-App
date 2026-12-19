using System.Windows;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// 2.44 (round 8, screen 6): Move a list into another list, or back to the top level. Only the list's own record
/// changes, so the lists and tasks inside it move with it. A list cannot go inside itself or a list under it; those
/// choices are shown but cannot be picked, with the reason beside them.
/// </summary>
public sealed class MoveListWindow : EditorWindow
{
    private readonly TaskList _list;
    /// <summary>The list this list was inside when the popup opened (0 = top level).</summary>
    private readonly long _openedParent;
    private readonly List<(long Id, RadioButton Button)> _choices = new();

    public static void Open(TaskList list)
    {
        var state = AppState.Current;
        var current = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == list.Id);
        if (current == null) { App.Current.Main.Snack("This list is no longer available."); return; }
        if (TaskLists.IsPending(current, state.Settings.TaskLists))
        { Ui.Info(TaskLists.PendingName + " always stays at the top level."); return; }
        new MoveListWindow(current).Open();
    }

    private MoveListWindow(TaskList list) : base($"Move the list “{list.Name}”", 480)
    {
        _list = list;
        var settings = AppState.Current.Settings;
        var tree = TaskTree.Of(settings.TaskLists);
        long here = _openedParent = tree.ParentOf(list.Id)?.Id ?? 0;
        var note = Ui.Sub("Choose where the list goes. The lists and tasks inside it move with it.");
        note.TextWrapping = TextWrapping.Wrap;
        Form.Children.Add(note);
        string group = Guid.NewGuid().ToString("N");
        var options = new StackPanel();
        void Choice(long id, string label, int depth)
        {
            string? problem = id == here ? null : tree.MoveProblem(list.Id, id, settings.ListLevels);
            var radio = new RadioButton
            {
                GroupName = group, IsChecked = id == here, IsEnabled = problem == null,
                Margin = new Thickness(Math.Min(depth, 8) * 22, 6, 0, 0),
                Content = id == here ? label + "  ·  it is here now" : problem == null ? label : label + "  ·  " + Short(problem),
                ToolTip = problem,
            };
            _choices.Add((id, WorkspaceUi.Identify(radio, $"move-list-to-{id}", "Move into " + label)));
            options.Children.Add(radio);
        }
        Choice(0, TaskTree.TopLevelName, 0);
        foreach (var (each, depth) in tree.Flat())
            Choice(each.Id, (each.Icon == null ? "" : each.Icon + " ") + each.Name + (TaskListCycle.IsRecursive(each) ? "  ↻" : ""), depth + 1);
        var scroll = Ui.Scroll(options);
        scroll.MaxHeight = 420;
        Form.Children.Add(scroll);
        AddButtons("Move");
        WorkspaceUi.Identify(this, "move-list-window", "Move list");
    }

    /// <summary>The reason as it fits beside a choice; the whole sentence is the choice's tooltip.</summary>
    private static string Short(string problem) => problem.StartsWith("A list cannot go inside itself", StringComparison.Ordinal)
        ? "a list cannot go inside itself or a list under it" : problem.StartsWith("That would make more", StringComparison.Ordinal)
        ? "too many levels" : "not possible";

    protected override bool Save()
    {
        var state = AppState.Current;
        var lists = state.Settings.TaskLists;
        var latest = TaskLists.Live(lists).FirstOrDefault(l => l.Id == _list.Id);
        if (latest == null || latest.UpdatedAt != _list.UpdatedAt)
        { ShowWarning("This list changed or was removed meanwhile. Close this window and try again."); return false; }
        var tree = TaskTree.Of(lists);
        long target = _choices.FirstOrDefault(c => c.Button.IsChecked == true).Id;
        long here = tree.ParentOf(latest.Id)?.Id ?? 0;
        // Compared with the place this popup opened with (2.44): a parent list that arrives while it is open must
        // not turn an unchanged choice into a move to the top level.
        if (!TaskLists.MoveChosen(_openedParent, target)) return true;   // nothing to move
        if (tree.MoveProblem(latest.Id, target, state.Settings.ListLevels) is { } problem) { ShowWarning(problem); return false; }
        var moved = TaskTree.Move(latest, target, state.Now);
        ItemsView.OpenBranch(target);   // the moved list is shown at once under its new list
        state.UpdateSettings(s => s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { moved }) });
        int inside = tree.Descendants(latest.Id).Count + TaskLists.Members(state.Data.Items, latest.Id, lists).Count;
        App.Current.Main.Snack(TaskTree.MovedMessage(latest.Name, target > 0 ? tree.PathText(target) : null, inside), () =>
        {
            // Undo puts the list back where it was, unless it changed again meanwhile.
            var now = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == moved.Id);
            if (now == null || now.UpdatedAt != moved.UpdatedAt) { App.Current.Main.Snack("The list changed again; Undo was not applied."); return; }
            if (here > 0 && TaskTree.Of(state.Settings.TaskLists).MoveProblem(now.Id, here) != null)
            { App.Current.Main.Snack("The list it was inside is no longer available; Undo was not applied."); return; }
            var back = TaskTree.Move(now, here, state.Now);
            state.UpdateSettings(s => s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { back }) });
        });
        return true;
    }
}
