using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    // Read on refresh, rather than caching with the shell. Settings can change while this page is off screen.
    private string DeckLayout => _tab == Tab.TASKS
        ? TaskCardLayouts.Normalize(AppState.Current.Settings.TaskCardLayout) : TaskCardLayouts.Classic;

    private bool InlineDeck => DeckLayout is TaskCardLayouts.Split or TaskCardLayouts.Gallery or TaskCardLayouts.Compact;
    private readonly HashSet<long> _deckDone = new();
    private double _deckChooserOffset;
    private ScrollViewer? _deckChooser;

    private sealed record DeckEntry(long Id, TaskList? List, CardPlace? Place)
    {
        public string Name => List?.Name ?? TaskLists.UngroupedName;
    }

    // The overview and each selected list keep their real navigation state. That preserves the quick-add
    // destination, voice context, alarm strip, draft, breadcrumb, back stack and linked task behaviour.
    private void ShowDecks(long now, List<TaskList> lists, TaskList? pending, bool showPending, bool showUngrouped,
        List<TaskList> ordered, Branch? branch, TaskTree tree, bool filtered, Dictionary<long, List<Item>> index)
    {
        string layout = DeckLayout;
        bool board = layout == TaskCardLayouts.Board, compact = layout == TaskCardLayouts.Compact;
        bool split = layout == TaskCardLayouts.Split, gallery = layout == TaskCardLayouts.Gallery;
        _listButtons.Clear();
        if (_deckChooser != null) _deckChooserOffset = _deckChooser.VerticalOffset;
        _deckChooser = null;

        // Un-grouped is also the destination of the overview's composer. Compact starts with all rows closed.
        long? selected = CurrentLocation.ListId;
        if (selected == null && (split || gallery) && showUngrouped) selected = TaskLists.UngroupedId;
        if (CurrentLocation.IsInsideList)
        {
            _title.Text = TaskScopeTitle("Tasks");
            _title.ToolTip = _title.Text;
            var scope = index[CurrentLocation.ListId!.Value];
            _count.Text = $"{scope.Count(i => !i.Done)} active · {scope.Count(i => i.Done)} done";
            _statusTabs.Visibility = Visibility.Collapsed; // Active and Completed are together on the card.
        }
        if (selected is > 0 && branch != null)
            foreach (var ancestor in tree.Path(selected.Value).SkipLast(1)) _openBranches.Add(ancestor.Id);

        var standing = new List<DeckEntry>();
        if (showPending && pending != null) standing.Add(new(pending.Id, pending, null));
        if (showUngrouped) standing.Add(new(TaskLists.UngroupedId, null, null));
        var entries = new List<DeckEntry>();
        void Visit(TaskList list, int depth)
        {
            var descendants = tree.Descendants(list.Id);
            int count = descendants.Count;
            bool? open = count > 0 && branch != null ? _openBranches.Contains(list.Id) : null;
            string? path = branch == null || gallery ? tree.InsideText(list.Id) : null;
            var place = new CardPlace(depth, open, Path: path,
                Inside: TaskTree.InsideSummary(count, index[list.Id].Count + descendants.Sum(child => index[child.Id].Count)));
            entries.Add(new(list.Id, list, place));
            if (open == true)
                foreach (var child in branch!.Order(tree.Children(list.Id))) Visit(child, depth + 1);
        }
        foreach (var root in ordered.Where(l => l.Id != pending?.Id)) Visit(root, 0);

        var chooser = new StackPanel();
        void Choose(DeckEntry entry)
        {
            if (compact && CurrentLocation.ListId == entry.Id) ShowTaskLists();
            else OpenTaskList(entry.Id);
        }
        FrameworkElement Card(DeckEntry entry) => DeckListCard(entry.Id, entry.Name, entry.List?.Icon ?? "🗂",
            entry.List, lists, pending, entry.Place, layout, entry.Id == selected, () => Choose(entry), index[entry.Id]);

        void AppendRow(DeckEntry entry)
        {
            var card = Card(entry);
            card.Margin = new Thickness(card.Margin.Left, 0, 0, compact ? 6 : 10);
            chooser.Children.Add(card);
            if (compact && entry.Id == selected)
            {
                var detail = DeckTasks(entry, index[entry.Id], now, layout, pending?.Id, lane: false);
                detail.Margin = new Thickness(16, 0, 0, 10);
                chooser.Children.Add(detail);
            }
        }

        if (gallery)
        {
            var tiles = new DeckGrid(210, 5, 12);
            foreach (var entry in standing.Concat(entries)) tiles.Children.Add(Card(entry));
            chooser.Children.Add(tiles);
        }
        else if (board)
        {
            var fixedCards = new DeckGrid(300, 2, 12);
            foreach (var entry in standing) fixedCards.Children.Add(Card(entry));
            chooser.Children.Add(fixedCards);
            if (entries.Count > 0)
            {
                chooser.Children.Add(Ui.Header("All lists"));
                var columns = new DeckGrid(314, 3, 14);
                StackPanel? lane = null;
                foreach (var entry in entries)
                {
                    if (entry.Place?.Depth == 0 || lane == null)
                    {
                        lane = new StackPanel();
                        var surface = Ui.Tile(lane, Ui.Res("LayerBrush"), 10, Ui.Res("BorderBrush"));
                        columns.Children.Add(WorkspaceUi.Identify(surface, $"deck-lane-{entry.Id}", entry.Name));
                    }
                    else
                    {
                        var trail = Ui.Sub("Inside " + tree.InsideText(entry.Id));
                        trail.Margin = new Thickness(2, 14, 0, 6);
                        lane.Children.Add(trail);
                    }
                    lane.Children.Add(Card(entry));
                    lane.Children.Add(DeckTasks(entry, index[entry.Id], now, layout, pending?.Id, lane: true));
                }
                chooser.Children.Add(columns);
            }
        }
        else
        {
            if (standing.Count != 0) chooser.Children.Add(Ui.Header("Always here"));
            foreach (var entry in standing) AppendRow(entry);
            bool grouped = false, others = false;
            foreach (var entry in entries)
            {
                if (entry.Place?.Depth == 0)
                {
                    bool pinned = entry.List?.Pinned == true;
                    if (!grouped && pinned) { chooser.Children.Add(Ui.Header("Pinned")); grouped = true; }
                    if (!others && !pinned) { chooser.Children.Add(Ui.Header("All lists")); others = true; }
                }
                AppendRow(entry);
            }
        }

        if (entries.Count == 0 && (filtered || standing.Count == 0 || board))
        {
            chooser.Children.Add(Ui.EmptyState(filtered ? "No lists match the filter" : standing.Count == 0 ?
                "No matching lists" : "No project lists yet", filtered ? "Try clearing the list filter." :
                standing.Count == 0 ? "Try a different search." : "Use New list to create your first column."));
            if (filtered) chooser.Children.Add(WorkspaceUi.Action("empty-clear-filters", "Clear filters", "Clear filters", ClearFilters));
        }

        FrameworkElement page;
        FrameworkElement? galleryDetail = null;
        var chosen = standing.Concat(entries).FirstOrDefault(e => e.Id == selected);
        if ((split || gallery) && chosen != null)
        {
            var detail = DeckTasks(chosen, index[chosen.Id], now, layout, pending?.Id, lane: false);
            if (split)
            {
                var rail = _deckChooser = Ui.Scroll(chooser);
                rail.Loaded += (_, _) => rail.ScrollToVerticalOffset(_deckChooserOffset);
                page = DeckSplit(rail, Ui.Scroll(detail));
            }
            else
            {
                detail.Margin = new Thickness(0, 18, 0, 0);
                chooser.Children.Add(detail);
                galleryDetail = detail;
                page = Ui.Scroll(chooser);
            }
        }
        else page = Ui.Scroll(chooser);
        WorkspaceUi.Identify(page, "task-deck-" + layout, "Task layout " + layout);
        ReplaceBody(page);
        // Keep the selected row reachable after switching lists or opening a nested search result.
        if (_revealDeckEntry && CurrentLocation.IsInsideList && _listButtons.TryGetValue(CurrentLocation.ListId!.Value, out var selectedButton))
        {
            FrameworkElement target = galleryDetail ?? selectedButton;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
            {
                if (target.IsLoaded)
                    target.BringIntoView(new Rect(0, 0, target.ActualWidth, Math.Min(target.ActualHeight, gallery ? 190 : 72)));
            });
        }
        _revealDeckEntry = false;
    }

    private bool _revealDeckEntry;

    private static Grid DeckSplit(ScrollViewer rail, ScrollViewer details)
    {
        // Keep the details first in the logical tree for the existing scroll memory.
        var grid = new Grid();
        grid.Children.Add(details);
        grid.Children.Add(rail);
        var first = new ColumnDefinition();
        var second = new ColumnDefinition();
        var top = new RowDefinition();
        var bottom = new RowDefinition();
        grid.ColumnDefinitions.Add(first);
        grid.ColumnDefinitions.Add(second);
        grid.RowDefinitions.Add(top);
        grid.RowDefinitions.Add(bottom);
        bool? stacked = null;
        void ArrangePanes(bool narrow)
        {
            if (narrow == stacked) return;
            stacked = narrow;
            first.MinWidth = narrow ? 0 : 290;
            first.MaxWidth = narrow ? double.PositiveInfinity : 430;
            first.Width = new GridLength(narrow ? 1 : 34, GridUnitType.Star);
            second.Width = narrow ? new GridLength(0) : new GridLength(66, GridUnitType.Star);
            top.Height = new GridLength(narrow ? 36 : 1, GridUnitType.Star);
            bottom.Height = narrow ? new GridLength(64, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(details, narrow ? 0 : 1);
            Grid.SetRow(details, narrow ? 1 : 0);
            rail.Margin = new Thickness(0, 0, narrow ? 0 : 10, narrow ? 12 : 0);
        }
        ArrangePanes(false);
        grid.SizeChanged += (_, _) => ArrangePanes(grid.ActualWidth < 690);
        return grid;
    }

    private FrameworkElement DeckTasks(DeckEntry entry, List<Item> members, long now, string layout, long? pendingId, bool lane)
    {
        int done = members.Count(i => i.Done);
        bool today = entry.Id == pendingId;
        bool gallery = layout == TaskCardLayouts.Gallery, compact = layout == TaskCardLayouts.Compact;
        bool filtered = Finding && CurrentLocation.IsInsideList && TaskFind.TaskFilterCount(_taskPriority, _taskDue) > 0;
        var section = WorkspaceUi.Identify(new StackPanel(), $"deck-tasks-{entry.Id}", "Tasks in " + entry.Name);
        var add = WorkspaceUi.Identify(Ui.Btn("+ Add task", () => ItemEditor.New(Tab.TASKS, listId: entry.Id)),
            $"deck-add-{entry.Id}", "Add a task to " + entry.Name);
        if (!compact && !lane)
        {
            var title = Ui.Text(entry.Name, 19, FontWeights.SemiBold, ListBrush(entry.List));
            var caption = Ui.Sub($"{members.Count - done} active · {done} done");
            double fraction = members.Count == 0 ? 0 : (double)done / members.Count;
            var meter = Ui.Ring(fraction, 54, Ui.Res("AccentBrush"), Ui.Res("NavSelectedBrush"),
                Ui.Text(members.Count == 0 ? "–" : fraction.ToString("0%"), 12, FontWeights.SemiBold), 4);
            add.Margin = new Thickness(8, 0, 16, 0);
            var heading = Ui.Columns("*,Auto,Auto", Ui.Stack(title, caption), add, meter);
            heading.Margin = new Thickness(0, 0, 0, 12);
            section.Children.Add(heading);
        }
        var visible = filtered ? members.Where(t => TaskFind.TaskMatches(t, _taskPriority, _taskDue)).ToList() : members;
        if (filtered)
        {
            var clear = WorkspaceUi.Action("deck-clear-filters", "Clear task filters", "Clear filters", ClearFilters);
            section.Children.Add(Ui.Columns("*,Auto", Ui.Sub($"{visible.Count} of {members.Count} shown by the filter"), clear));
        }

        List<Item> Ordered(bool completed)
        {
            var tasks = visible.Where(t => t.Done == completed);
            var sort = AppState.Current.Phone.Sort(Tab.TASKS);
            var groups = Finding
                ? TaskFind.GroupTasks(tasks, _taskSort, _taskReversed, completed, now, sort, Tab.TASKS, true)
                : ItemRules.GroupForSort(tasks.ToList(), completed, now, sort, Tab.TASKS, true);
            if (today && !completed) groups = TaskFind.AsToday(groups, now);
            return groups.SelectMany(g => g.Items).ToList();
        }

        Panel Cards(List<Item> items)
        {
            var rows = new DeckGrid(gallery ? 340 : 270, gallery ? 2 : 1, compact ? 3 : 9);
            // Bound the work on a multi-list board. Its list heading and the last link open all items.
            foreach (var t in items.Take(lane ? 6 : items.Count))
            {
                var card = DeckTaskCard(t, now, layout, today ? TaskBadge(t, always: true) : null, today);
                card.Margin = new Thickness(0);
                rows.Children.Add(card);
            }
            if (lane && items.Count > 6)
            {
                var more = WorkspaceUi.Link($"deck-all-{entry.Id}-{items[0].Done}", "Open " + entry.Name,
                    $"View all {items.Count} " + (items[0].Done ? "completed tasks" : "active tasks"), () =>
                    {
                        OpenTaskList(entry.Id);
                        SetDoneView(items[0].Done);
                    });
                rows.Children.Add(more);
            }
            return rows;
        }

        var active = Ordered(false);
        if (active.Count != 0) section.Children.Add(Cards(active));
        else
        {
            string message = filtered ? "No active tasks match" : done > 0 ? "All caught up" : "No tasks yet";
            string hint = filtered ? "Clear the filter to see every task." :
                TaskListCycle.IsRecursive(entry.List) ? TaskListCycle.Label(entry.List!) :
                today ? "Add a task here or include one from another list." :
                done > 0 ? "Completed tasks are below." : "Add a task to get started.";
            var empty = Ui.EmptyState(message, hint);
            empty.Padding = new Thickness(8, compact ? 10 : 24, 8, compact ? 10 : 24);
            section.Children.Add(empty);
        }
        var completed = Ordered(true);
        if (completed.Count > 0)
        {
            bool expanded = _deckDone.Contains(entry.Id) || (_doneView && CurrentLocation.ListId == entry.Id);
            var fold = WorkspaceUi.Identify(new Expander
            {
                Header = Ui.Text($"Completed · {completed.Count}", 13, FontWeights.SemiBold, Ui.Res("InkSubtleBrush")),
                Margin = new Thickness(0, 10, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsExpanded = expanded,
            }, $"deck-done-{entry.Id}", "Completed tasks in " + entry.Name);
            if (expanded) fold.Content = Cards(completed);
            fold.Expanded += (_, _) =>
            {
                _deckDone.Add(entry.Id);
                fold.Content ??= Cards(completed);
            };
            fold.Collapsed += (_, _) =>
            {
                _deckDone.Remove(entry.Id);
                if (entry.Id == CurrentLocation.ListId) _doneView = false;
            };
            section.Children.Add(fold);
        }
        if (lane || compact)
        {
            add.Margin = new Thickness(0, 8, 0, 0);
            add.HorizontalAlignment = lane ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            section.Children.Add(add);
        }
        if (lane) section.Margin = new Thickness(0, 9, 0, 0);
        if (lane || gallery) return section;
        return Ui.Tile(section, Ui.Res("CardBrush"), compact ? 10 : 16, Ui.Res("BorderBrush"));
    }

    // All tasks, command views and a board's full-list page retain their existing day and sort groups.
    private ScrollViewer DeckGroupBody(List<Item> shown, long now)
    {
        var body = new StackPanel();
        string layout = DeckLayout;
        foreach (var group in Groups(shown, now))
        {
            var heading = Ui.Header($"{group.Label} · {group.Items.Count}");
            if (group.Key == "overdue") heading.Foreground = Ui.Res("DangerBrush");
            body.Children.Add(heading);
            var rows = new DeckGrid(330, layout == TaskCardLayouts.Gallery ? 2 : layout == TaskCardLayouts.Board ? 3 : 1,
                layout == TaskCardLayouts.Compact ? 3 : 9);
            foreach (var task in group.Items)
            {
                var card = DeckTaskCard(task, now, layout, TaskBadge(task, always: InPendingList), InPendingList);
                card.Margin = new Thickness(0);
                rows.Children.Add(card);
            }
            body.Children.Add(rows);
        }
        return Ui.Scroll(body);
    }

    // A uniform grid makes every row as tall as the tallest item in the entire view. Measure each row
    // independently so one long note doesn't add blank space to every other row.
    private sealed class DeckGrid : Panel
    {
        private readonly double _minimum, _gap;
        private readonly int _limit;
        private int _columns = 1;

        public DeckGrid(double minimum, int limit, double gap)
        {
            _minimum = minimum;
            _limit = limit;
            _gap = gap;
        }

        protected override Size MeasureOverride(Size available)
        {
            int total = InternalChildren.Count;
            if (total == 0) return default;
            double width = double.IsFinite(available.Width) ? available.Width : _minimum;
            _columns = Math.Clamp((int)((width + _gap) / (_minimum + _gap)), 1, Math.Min(total, _limit));
            double cell = Math.Max(0, (width - (_columns - 1) * _gap) / _columns);
            foreach (UIElement child in InternalChildren)
                child.Measure(new Size(cell, double.PositiveInfinity));
            return new Size(width, Rows(cell, false));
        }

        protected override Size ArrangeOverride(Size final)
        {
            Rows(Math.Max(0, (final.Width - (_columns - 1) * _gap) / _columns), true);
            return final;
        }

        private double Rows(double cell, bool arrange)
        {
            double y = 0;
            for (int start = 0; start < InternalChildren.Count; start += _columns)
            {
                int end = Math.Min(start + _columns, InternalChildren.Count);
                double height = 0;
                for (int i = start; i < end; i++) height = Math.Max(height, InternalChildren[i].DesiredSize.Height);
                if (start > 0) y += _gap;
                if (arrange)
                    for (int i = start; i < end; i++)
                        InternalChildren[i].Arrange(new Rect((i - start) * (cell + _gap), y, cell, height));
                y += height;
            }
            return y;
        }
    }
}
