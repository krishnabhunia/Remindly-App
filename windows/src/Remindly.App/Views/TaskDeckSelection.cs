using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    private readonly TaskDeckSelection _selection = new();
    private readonly List<(Item Task, CheckBox Box)> _deckChecks = new();
    private readonly Border _deckToolbar = new() { Visibility = Visibility.Collapsed };
    private bool _selectionQueued;
    private string _selectionSearch = "";

    private void BeginDeckSelection()
    {
        if (_tab != Tab.TASKS) return;
        _deckChecks.Clear();
        _deckToolbar.Visibility = Visibility.Collapsed;
        _deckToolbar.Child = null;
        if (DeckLayout == TaskCardLayouts.Classic || _search.Text != _selectionSearch) _selection.All(false);
        _selectionSearch = _search.Text;
        QueueSelection();
    }

    // A fold can load completed cards lazily. Wait for layout before computing the visible IDs.
    private void QueueSelection()
    {
        if (_selectionQueued) return;
        _selectionQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _selectionQueued = false;
            UpdateSelection();
        });
    }

    private CheckBox DeckSelectionCheck(Item item)
    {
        string name = "Select " + item.Title;
        var box = WorkspaceUi.Identify(new CheckBox
        {
            IsChecked = _selection.Contains(item.Id), ToolTip = name, Cursor = Cursors.Hand,
            VerticalContentAlignment = VerticalAlignment.Center
        }, $"select-task-{item.Id}", name);
        _deckChecks.Add((item, box));
        box.IsVisibleChanged += (_, _) => QueueSelection();
        box.Click += (_, e) =>
        {
            e.Handled = true;
            UpdateSelection(() => _selection.Tick(item.Id, box.IsChecked == true,
                Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)));
        };
        return box;
    }

    private bool DeckShortcut(Key key, ModifierKeys modifiers)
    {
        if (DeckLayout == TaskCardLayouts.Classic || _deckChecks.Count == 0) return false;
        if (key == Key.A && modifiers == ModifierKeys.Control) UpdateSelection(() => _selection.All(true));
        else if (key == Key.Escape && modifiers == ModifierKeys.None && _selection.Count > 0)
            UpdateSelection(() => _selection.All(false));
        else return false;
        return true;
    }

    private void UpdateSelection(Action? change = null)
    {
        var visible = _deckChecks.Where(c => c.Box.IsVisible && c.Box.IsEnabled)
            .Select(c => c.Task).DistinctBy(i => i.Id).ToList();
        _selection.Show(visible.Select(t => t.Id));
        change?.Invoke();
        foreach (var (task, box) in _deckChecks) box.IsChecked = _selection.Contains(task.Id);
        if (_selection.Available == 0)
        {
            _deckToolbar.Visibility = Visibility.Collapsed;
            _deckToolbar.Child = null;
            return;
        }

        var tasks = visible.Where(t => _selection.Contains(t.Id)).ToList();
        var state = AppState.Current;
        long now = state.Now;
        var all = WorkspaceUi.Identify(new CheckBox
        {
            Content = $"Select all ({visible.Count})", VerticalAlignment = VerticalAlignment.Center,
            IsChecked = tasks.Count == 0 ? false : tasks.Count == visible.Count ? true : null,
            ToolTip = "Select the visible tasks once each (Ctrl+A). Shift+click selects a range.",
            Margin = new Thickness(0, 0, 14, 0)
        }, "deck-select-all", "Select all visible tasks");
        all.Click += (_, _) => UpdateSelection(() => _selection.All(tasks.Count != visible.Count));
        var count = WorkspaceUi.Identify(Ui.Text($"{tasks.Count} selected", 13, FontWeights.SemiBold,
            Ui.Res("AccentInkBrush")), "deck-selected-count", $"{tasks.Count} selected");
        count.VerticalAlignment = VerticalAlignment.Center;
        count.Margin = new Thickness(0, 0, 12, 0);
        var row = Ui.Row(all, count);
        row.HorizontalAlignment = HorizontalAlignment.Left;
        void Command(DeckAction action, string name, string glyph, string tone, string? tip = null)
        {
            var eligible = tasks.Where(t => TaskBatch.CanApply(action, t, state.Settings.TaskLists, now)).ToList();
            if (eligible.Count == 0) return;
            if (eligible.Count != tasks.Count || action is DeckAction.Done or DeckAction.Reopen)
                name += $" ({eligible.Count})";
            var button = WorkspaceUi.RowIcon("deck-bulk-" + action.ToString().ToLowerInvariant(),
                name, glyph, () => RunBatch(action, eligible), tone, round: true);
            bool keepLabel = action is DeckAction.Done or DeckAction.Reopen;
            bool compact = ActualWidth > 0 && ActualWidth < 1050;
            StyleDeckAction(button, true, false, compact && !keepLabel ? null : name);
            if (tip != null) button.ToolTip = tip;
            row.Children.Add(button);
        }

        if (tasks.Count == 0)
        {
            var hint = Ui.Sub("Select tasks to apply an action together. Shift+click selects a range.");
            hint.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(hint);
        }
        else
        {
            Command(DeckAction.Done, "Done", Glyphs.Check, "green");
            Command(DeckAction.Reopen, "Reopen", Glyphs.Back, "green");
            Command(DeckAction.Snooze, "Snooze", Glyphs.Snooze, "indigo", $"Snooze for {state.Phone.SnoozeMinutes} minutes");
            Command(DeckAction.Wake, "Cancel snooze", Glyphs.Clock, "indigo");
            Command(DeckAction.Today, "Today", Glyphs.Calendar, "orange", "Set the due date to today");
            Command(DeckAction.Move, "Move", Glyphs.MoveToList, "blue");
            Command(DeckAction.Priority, "Priority", "\uE7C1", "violet");
            Command(DeckAction.Link, "Link", Glyphs.Bell, "teal", "Add a reference to Today's Pending");
            Command(DeckAction.Unlink, "Unlink", Glyphs.BellOff, "teal", "Remove only the reference from Today's Pending");
            Command(DeckAction.Delete, "Delete", Glyphs.Delete, "red", "Move selected tasks to the Bin");
            row.Children.Add(WorkspaceUi.Action("deck-bulk-clear", "Clear selection", "Clear",
                () => UpdateSelection(() => _selection.All(false))));
        }
        _deckToolbar.Child = DeckStrip(row);
        _deckToolbar.Background = Ui.Res(tasks.Count == 0 ? "CardBrush" : "NavSelectedBrush");
        _deckToolbar.Padding = new Thickness(12, 7, 12, 7);
        _deckToolbar.CornerRadius = new CornerRadius(8);
        _deckToolbar.Margin = new Thickness(0, 0, 0, 9);
        _deckToolbar.Visibility = Visibility.Visible;
    }

    private void DeckChoices(IEnumerable<(string Label, Action Choose)> choices)
    {
        var menu = new ContextMenu();
        foreach (var (label, choose) in choices)
        {
            var entry = new MenuItem { Header = new TextBlock { Text = label } };
            entry.Click += (_, _) => choose();
            menu.Items.Add(entry);
        }
        if (Keyboard.FocusedElement is Button button) WorkspaceUi.ShowMenu(button, menu);
        else { menu.PlacementTarget = this; menu.IsOpen = true; }
    }

    private void SetDeckPriority(IReadOnlyList<Item> items) => PickDeckPriority(items, false);

    private void PickDeckPriority(IReadOnlyList<Item> items, bool bulk)
    {
        var options = new List<(string, Action)>();
        foreach (var level in Enum.GetValues<Priority>())
            options.Add((level.ToString()[..1] + level.ToString()[1..].ToLowerInvariant(),
                () => ApplyBatch(DeckAction.Priority, items, bulk, priority: level)));
        options.Add(("No priority", () => ApplyBatch(DeckAction.Priority, items, bulk)));
        DeckChoices(options);
    }

    private void RunBatch(DeckAction action, IReadOnlyList<Item> items)
    {
        if (action == DeckAction.Priority) { PickDeckPriority(items, true); return; }
        if (action == DeckAction.Move)
        {
            var tree = TaskTree.Of(AppState.Current.Settings.TaskLists);
            var choices = new List<(string, Action)>();
            void Add(long id, string text) => choices.Add((text, () => ApplyBatch(action, items, true, destination: id)));
            Add(TaskLists.UngroupedId, TaskLists.UngroupedName);
            foreach (var (list, _) in tree.Flat()) Add(list.Id, tree.PathText(list.Id));
            DeckChoices(choices);
            return;
        }
        if (action == DeckAction.Delete && !Ui.Confirm($"Move {items.Count} selected task(s) to the Bin? This also removes their references from Today's Pending.")) return;
        ApplyBatch(action, items, true);
    }

    private void ApplyBatch(DeckAction action, IReadOnlyList<Item> items, bool bulk,
        Priority? priority = null, long? destination = null)
    {
        var state = AppState.Current;
        TaskList? Target() => TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == destination);
        bool recursive = destination is > 0 && TaskListCycle.IsRecursive(Target());
        if (recursive && items.Any(t => t.RepeatMode != "OFF" && t.ListId != destination) &&
            !Ui.Confirm("The destination list repeats. Moving the selected tasks will turn off their individual repeats. Continue?")) return;
        if (action == DeckAction.Link) PendingListId();

        // Confirmation, an open menu or a sync can change the selection. Never commit stale edits.
        var current = state.LiveItems(Tab.TASKS).ToDictionary(t => t.Id);
        if (items.Any(t => !current.TryGetValue(t.Id, out var latest) || latest != t ||
                DoneFlow.IsBusy(DoneFlow.Key(t)) || (bulk && !_selection.Contains(t.Id))) ||
            (destination is > 0 && (Target() is not { } target || TaskListCycle.IsRecursive(target) != recursive ||
                TaskLists.IsPending(target, state.Settings.TaskLists))))
        {
            App.Current.Main.Snack("The tasks or destination changed. Review the selection and try again.");
            return;
        }
        long now = state.Now;
        var edits = items.Select(t => (Before: t, After: TaskBatch.Apply(action, t, state.Settings, now, priority, destination)))
            .Where(pair => pair.Before != pair.After).ToList();
        if (edits.Count == 0) { App.Current.Main.Snack("No changes needed."); return; }

        if (bulk) _selection.All(false);
        state.UpsertMany(edits.Select(e => e.After));
        var saved = state.Data.Items.ToDictionary(t => t.Id);
        var change = action switch
        {
            DeckAction.Done => "marked done", DeckAction.Reopen => "reopened", DeckAction.Delete => "moved to the Bin",
            DeckAction.Link => "linked to Today's Pending", DeckAction.Unlink => "unlinked from Today's Pending",
            DeckAction.Today => "due today", DeckAction.Snooze => "snoozed", DeckAction.Wake => "unsnoozed",
            DeckAction.Move => "moved", _ => "updated",
        };
        App.Current.Main.Snack($"{edits.Count} {(edits.Count == 1 ? "task" : "tasks")} {change}", () =>
        {
            // Undo only this operation. Preserve newer edits, sync changes and unrelated tasks.
            var latest = state.Data.Items.ToDictionary(t => t.Id);
            var restore = edits.Where(e => latest.TryGetValue(e.Before.Id, out var item) && item == saved[e.Before.Id])
                .Select(e => e.Before).ToList();
            if (restore.Count != 0) state.UpsertMany(restore);
            if (restore.Count != edits.Count) App.Current.Main.Snack("Tasks edited since this action were left unchanged.");
        });
    }
}
