using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>Tasks and Learn; navigation, membership and the desktop design are independent.</summary>
public sealed partial class ItemsView : DockPanel, IPage, IMessageHost, IKeepsPlace
{
    public const string AllView = "ALL";
    public sealed record QuickView(string Code, string Label, string Dot);
    public static readonly QuickView[] QuickViews =
    {
        new("TODAY", "Today", "#9B8CFF"), new("OVERDUE", "Overdue", "#F87171"),
        new("UPCOMING", "Next 7 days", "#60A5FA"), new("REPEATING", "Repeating", "#34D399"),
        new("PERSONAL", "Personal", "#A0A6B3"),
    };
    public static string CommandView { get; set; } = AllView;
    public static bool Matches(string view, Item i, long now)
    {
        if (view == AllView) return true;
        if (i.Done) return false;
        long today = Clock.StartOfDay(now), tomorrow = Clock.StartOfNextDay(now);
        return view switch
        {
            "TODAY" => i.DueAt is long d && d < tomorrow,
            "OVERDUE" => i.DueAt is long d && d < today,
            "UPCOMING" => i.DueAt is long d && d >= tomorrow && d < Clock.FromLocal(Clock.LocalDate(now).AddDays(8)),
            "REPEATING" => i.RepeatMode != "OFF", "PERSONAL" => i.Personal, _ => true,
        };
    }

    private readonly Tab _tab;
    private readonly string _design = Theme.Design;
    private readonly TextBlock _title;
    private readonly TextBlock _count = Ui.Sub("");
    private readonly ContentControl _body = new() { Focusable = false };
    private bool _doneView;

    public ItemsView(Tab tab)
    {
        _tab = tab;
        LastChildFill = true;
        _title = Ui.H1(TabNames.Title(tab));
        if (_design == Designs.Hub) _title.FontSize = 28;
        BuildWorkspaceChrome();
        Children.Add(_body);
        _ready = true;
    }

    private void QuickAdd()
    {
        ValidateQuickAdd();
        if (!_addButton.IsEnabled) return;
        var destination = TaskListForNew ?? (CurrentLocation.IsOverview ? null : (_destination.SelectedItem as DestinationChoice)?.Id);
        bool? referenced = _tab == Tab.TASKS
            ? TaskWorkspaceRules.QuickAddReferenced(CurrentLocation, PendingListId(), _alsoPending.IsChecked == true) : null;
        string typed = _quick.Text.Trim();
        var settings = AppState.Current.Settings;
        // Design A, Tasks: spelling and grammar are checked before the task is added (approved 19 Dec 2026).
        var found = _tab == Tab.TASKS ? TextCheckRules.ForAdd(typed, settings, Theme.Design, settings.CheckQuickAdd) : null;
        if (found == null) { if (AddQuick(_tab, typed, destination, referenced)) _quick.Clear(); return; }
        if (CheckModes.Normalize(settings.AddCheck) == CheckModes.Auto)
        {
            if (AddChecked(_tab, typed, found.Apply(), found.Fixes.Count(), destination, referenced)) _quick.Clear();
            return;
        }
        // Ask: always in a popup. Keep editing leaves the words in the box, and the next Add opens the popup again.
        // The list and the Today's Pending choice are the ones of the moment Add was pressed.
        TextCheckWindow.Open(found, outcome =>
        {
            if (outcome.Choice == CheckChoice.KeepEditing) { _quick.Focus(); _quick.CaretIndex = _quick.Text.Length; return; }
            if (AddChecked(_tab, typed, outcome.Texts[0], outcome.Corrected, destination, referenced)) _quick.Clear();
        });
    }

    /// <summary>
    /// Adds a task whose words went through the check before adding. The message then offers Undo correction (the
    /// task shows the typed words again) and Undo add (the task is removed).
    /// </summary>
    internal static bool AddChecked(Tab tab, string typed, string text, int corrected, long? taskListId, bool? inPending = null)
    {
        if (AddQuickItem(tab, text, taskListId, inPending) is not { } item) return false;
        var state = AppState.Current;
        var main = App.Current.Main;
        string where = TaskWorkspaceRules.AddedMessage(item.Group ?? TaskLists.UngroupedName, item.InPending == true);
        void UndoAdd()
        {
            if (state.Item(item.Id) is not { DeletedAt: null } added) return;
            state.DeleteForever(added);
            main.Snack("Add undone. The task was not kept.");
        }
        if (corrected > 0 && text != typed)
            main.Snack($"{where}. {TextCheck.CorrectedNote(corrected)}", () =>
            {
                if (state.Item(item.Id) is not { DeletedAt: null } added) return;
                state.Upsert(added with { Title = typed });
                main.Snack($"{where}. Correction undone: the task shows what you typed.", UndoAdd, "Undo add");
            }, "Undo correction", UndoAdd, "Undo add");
        else main.Snack($"{where} as typed.", UndoAdd, "Undo add");
        return true;
    }

    /// <summary>
    /// Command-bar callers use the same current-list destination rules as the page. 2.43: a task with no list goes
    /// to Un-grouped; Today's Pending shows it as a reference when <paramref name="inPending"/> says so (null: the
    /// open page decides inside Today's Pending, else Settings → "Also add to Today's Pending" starts ticked).
    /// </summary>
    public static bool AddQuick(Tab tab, string text, long? taskListId = null, bool? inPending = null) =>
        AddQuickItem(tab, text, taskListId, inPending) != null;

    /// <summary>Adds the task and returns it, or null when nothing was added.</summary>
    private static Item? AddQuickItem(Tab tab, string text, long? taskListId, bool? inPending)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        var state = AppState.Current;
        long pendingId = tab == Tab.TASKS ? PendingListId() : 0;
        if (tab == Tab.TASKS)
        {
            var open = App.Current.Main.Page.Content is ItemsView view && view._tab == Tab.TASKS && view.CurrentLocation.IsInsideList
                ? view.TaskListForNew : null;
            taskListId ??= open;
            inPending ??= open == pendingId || taskListId == pendingId || state.Settings.AddToPendingDefault;
            if (taskListId == pendingId) { taskListId = TaskLists.UngroupedId; inPending = true; }
        }
        if (ItemRules.DupActiveMatch(state.Data.Items, tab, text) && !Ui.Confirm($"\"{text}\" is already on your {TabNames.Title(tab)} list. Add it again?")) return null;
        var item = state.WithNewDue(state.NewItem(tab, text));
        if (tab == Tab.TASKS)
        {
            TaskList? list = null;
            if (taskListId is > 0)
            {
                list = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == taskListId);
                if (list == null) { App.Current.Main.Snack("The selected task list is no longer available."); return null; }
            }
            item = TaskLists.Place(item, list, inPending == true, state.Settings.TaskLists, state.Now);
        }
        state.Upsert(item);
        App.Current.Main.Snack(tab == Tab.TASKS
            ? TaskWorkspaceRules.AddedMessage(item.Group ?? TaskLists.UngroupedName, item.InPending == true) : $"Added to {TabNames.Title(tab)}");
        return item;
    }

    /// <summary>The tasks a list shows now. Today's Pending: its references, a Done one until the next morning (or as set).</summary>
    internal static List<Item> ListMembers(long listId)
    {
        var state = AppState.Current;
        return TaskLists.Members(state.Data.Items, listId, state.Settings.TaskLists, state.Now, state.Settings.PendingDoneLeaves);
    }

    public void Refresh()
    {
        if (!_ready || _restoring) return;
        ReconcileNavigation();
        DeckBegin();
        var state = AppState.Current;
        long now = state.Now;
        var query = _search.Text.Trim();
        var live = ScopeToTaskList(state.LiveItems(_tab)).ToList();
        var view = HasCommandFilter ? CurrentLocation.QuickView : AllView;
        var scoped = live.Where(i => i.Done || Matches(view, i, now)).ToList();
        UpdateWorkspaceChrome(scoped);
        // Design A (round 3, step 4): a search shows lists and tasks from everywhere on its own results page.
        if (Searching) { ShowSearchResults(now, query); return; }
        if (TryShowTaskLists(now, query)) return;
        var shown = scoped.Where(i => i.Done == _doneView)
            .Where(i => query.Length == 0 || i.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.Notes.Contains(query, StringComparison.OrdinalIgnoreCase) || (i.Topic ?? "").Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (_tab == Tab.TASKS && !CurrentLocation.IsInsideList && (i.Group ?? "").Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
        // Design A: the Filter button narrows the tasks by priority and due date.
        int inView = shown.Count;
        bool filtered = Finding && TaskFind.TaskFilterCount(_taskPriority, _taskDue) > 0;
        if (filtered) shown = shown.Where(i => TaskFind.TaskMatches(i, _taskPriority, _taskDue)).ToList();
        _title.Text = TaskScopeTitle(view == AllView ? TabNames.Title(_tab) : QuickViews.First(v => v.Code == view).Label);
        _title.ToolTip = _title.Text;
        // 2.44: a list that holds lists says so first, and shows them above its own tasks.
        var listsInside = ListsInside();
        _count.Text = (listsInside.Count > 0 ? $"{(listsInside.Count == 1 ? "1 list" : listsInside.Count + " lists")} inside · " : "") +
            $"{scoped.Count(i => !i.Done)} active · {ItemRules.PendingTodayCount(scoped, _tab, now)} due today or overdue · {scoped.Count(i => i.Done)} done" +
            (query.Length > 0 ? $" · {shown.Count} matches" : "") + (filtered ? $" · {shown.Count} of {inView} shown by the filter" : "");
        _listButtons.Clear();
        if (shown.Count == 0 && filtered && inView > 0)
        {
            var none = Ui.Stack(Ui.EmptyState("No task matches the filters", "Clear the filters to see every task."));
            none.Children.Add(WorkspaceUi.Action("empty-clear-filters", "Clear filters", "Clear filters", ClearFilters));
            ReplaceBody(WithListsInside(Ui.Scroll(none), listsInside));
            return;
        }
        if (shown.Count == 0)
        {
            var empty = Ui.Stack(Ui.EmptyState(TaskWorkspaceRules.EmptyTitle(query.Length > 0, _doneView), query.Length > 0
                ? "Try another search or clear it. Active and Done are searched separately."
                : _doneView ? "Completed tasks will appear here." : "Add a task to this view, or check Done."));
            if (query.Length > 0) empty.Children.Add(WorkspaceUi.Action("empty-clear-search", "Clear search", "Clear search", () => _search.Clear()));
            else if (!_doneView && scoped.Any(i => i.Done))
                empty.Children.Add(WorkspaceUi.Action("empty-show-done", "Show completed tasks", "Show Done", () => SetDoneView(true)));
            ReplaceBody(WithListsInside(Ui.Scroll(empty), listsInside));
            return;
        }
        ReplaceBody(WithListsInside(_design switch
        {
            Designs.Board when !_doneView => BoardBody(shown, now),
            Designs.Command => TableBody(shown, now),
            Designs.Hub => TileBody(shown, now),
            _ => ListBody(shown, now),
        }, listsInside));
    }

    /// <summary>The lists directly inside the open list (2.44), by name; none for Today's Pending, Un-grouped and All tasks.</summary>
    private List<TaskList> ListsInside() =>
        _tab == Tab.TASKS && CurrentLocation.IsInsideList && !HasCommandFilter && CurrentLocation.ListId is > 0 and var id
            ? TaskTree.Of(AppState.Current.Settings.TaskLists).Children(id) : new List<TaskList>();

    /// <summary>
    /// Round 8, screen 5: "Lists inside {name}" above the tasks of an open list. Each list is a card as on the Tasks
    /// page, with its own icons. A list with nothing inside gets its page exactly as before.
    /// </summary>
    private UIElement WithListsInside(UIElement body, List<TaskList> inside)
    {
        if (inside.Count == 0 || Deck == CardLayouts.Panes) return body;
        var lists = TaskLists.Live(AppState.Current.Settings.TaskLists);
        var tree = TaskTree.Of(lists);
        var pending = TaskLists.Pending(lists);
        var cards = new StackPanel();
        cards.Children.Add(WorkspaceUi.Identify(Ui.Header("Lists inside " + (CurrentList?.Name ?? "this list")), "lists-inside-heading", "Lists inside"));
        foreach (var list in inside)
        {
            int deeper = tree.Descendants(list.Id).Count;
            cards.Children.Add(ListCard(list.Id, list.Name, list.Icon, list, lists, pending,
                new CardPlace(Inside: TaskTree.InsideSummary(deeper, deeper > 0 ? TasksInAll(tree, list.Id) : 0))));
        }
        var tasks = WorkspaceUi.Identify(Ui.Header("Tasks in " + (CurrentList?.Name ?? "this list")), "lists-inside-tasks-heading", "Tasks");
        tasks.Margin = new Thickness(tasks.Margin.Left, 6, tasks.Margin.Right, 6);
        cards.Children.Add(tasks);
        var top = Ui.Scroll(DeckGrouped(cards));
        top.MaxHeight = 250;
        top.Margin = new Thickness(0, 0, 0, 4);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        // The tasks go in first, so the page's scroll position is still read from and restored to them.
        Grid.SetRow(body, 1); grid.Children.Add(body);
        Grid.SetRow(top, 0); grid.Children.Add(top);
        return WorkspaceUi.Identify(grid, "lists-inside", "Lists inside and tasks");
    }

    /// <summary>The phone's sort for this tab (approved S7); the Day Board keeps its day columns.</summary>
    private List<DayGroup<Item>> Groups(List<Item> shown, long now)
    {
        var groups = Finding
            // Design A (round 3, step 4): the Sort button can choose another order on this PC; until then it is the phone's.
            ? TaskFind.GroupTasks(shown, _taskSort, _taskReversed, _doneView, now, AppState.Current.Phone.Sort(_tab), _tab, CurrentLocation.IsInsideList)
            : ItemRules.GroupForSort(shown, _doneView, now,
                AppState.Current.Phone.Sort(_tab), _tab, _tab == Tab.TASKS && CurrentLocation.IsInsideList);
        // 2.38: inside Today's Pending the Active tasks are all today's — one group, no Overdue.
        return InPendingList && !_doneView ? TaskFind.AsToday(groups, now) : groups;
    }

    /// <summary>True while Today's Pending is the open list: its cards read today's date, without a time (2.38).</summary>
    private bool InPendingList => _tab == Tab.TASKS && CurrentLocation.IsInsideList &&
        TaskLists.Pending(AppState.Current.Settings.TaskLists)?.Id == CurrentLocation.ListId;

    /// <summary>Which parts of a card the phone shows for this item's tab (approved S5).</summary>
    private static CardParts Parts(Item item) => AppState.Current.Phone.Card(item.Tab);

    private static ScrollViewer? FindScroll(DependencyObject? d)
    {
        if (d == null) return null;
        if (d is ScrollViewer scroll) return scroll;
        foreach (var child in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            if (FindScroll(child) is { } found) return found;
        return null;
    }

    private UIElement ListBody(List<Item> shown, long now)
    {
        var list = new StackPanel();
        foreach (var group in Groups(shown, now))
        {
            var header = Ui.Header($"{group.Label} · {group.Items.Count}");
            if (group.Key == "overdue") header.Foreground = Ui.Res("DangerBrush");
            list.Children.Add(header);
            foreach (var item in group.Items) list.Children.Add(TaskCardFor(item, now, TaskBadge(item, always: InPendingList), InPendingList));
        }
        // Round 9c: the line that selects and acts on several task cards stays above them.
        return WithSelectBar(Ui.Scroll(DeckGrouped(list)), _doneView ? "done" : "active");
    }

    private UIElement BoardBody(List<Item> shown, long now)
    {
        var state = AppState.Current;
        var grid = new UniformGrid4();
        foreach (var column in InPendingList ? DesktopViews.BoardColumnsAsToday(shown, now) : DesktopViews.BoardColumns(shown, now))
        {
            bool overdue = column.Key == DesktopViews.Overdue;
            var stack = new StackPanel();
            var day = column.Key switch
            {
                DesktopViews.Today => Clock.ToLocal(now).ToString("ddd d", CultureInfo.InvariantCulture) + " · ",
                DesktopViews.Tomorrow => Clock.ToLocal(now).AddDays(1).ToString("ddd d", CultureInfo.InvariantCulture) + " · ", _ => "",
            };
            stack.Children.Add(Ui.Columns("*,Auto", Ui.Text(column.Label, 15, FontWeights.ExtraBold,
                overdue ? Ui.Res("DangerBrush") : Ui.Res("InkBrush"), wrap: false), Ui.Sub(day + column.Items.Count)));
            ((Grid)stack.Children[0]).Margin = new Thickness(4, 2, 4, 10);
            foreach (var item in column.Items) stack.Children.Add(BoardCard(item, now));
            if (column.Items.Count == 0) stack.Children.Add(Ui.Sub("Nothing here"));
            Button footer;
            if (overdue)
            {
                footer = Ui.Btn("Move all to today", () =>
                {
                    var snapshot = state.TakeSnapshot();
                    state.UpsertMany(column.Items.Select(i => DesktopViews.MoveToTodayAt(i, state.Now, state.Phone.DueMinuteOfDay)));
                    App.Current.Main.Snack($"{column.Items.Count} moved to today", () => state.Restore(snapshot));
                });
                footer.IsEnabled = column.Items.Count > 0;
            }
            else
            {
                long? due = column.Key switch
                {
                    DesktopViews.Today => NextLocalHour(now),
                    DesktopViews.Tomorrow => Clock.FromLocal(Clock.LocalDate(now).AddDays(1).AddMinutes(state.Phone.DueMinuteOfDay)), _ => null,
                };
                footer = Ui.Btn("+ Add " + (column.Key == DesktopViews.Later ? "for later" : "to " + column.Label.ToLowerInvariant()), () => CreateTask(due));
            }
            footer.HorizontalAlignment = HorizontalAlignment.Stretch; footer.Background = Brushes.Transparent; footer.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(footer);
            grid.Children.Add(new Border
            {
                Background = overdue ? Ui.Res("DangerSoftBrush") : column.Key == DesktopViews.Today ? Ui.Res("AccentSoftBrush") : Ui.Res("NavSelectedBrush"),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(10), Margin = new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Top, Child = stack,
            });
        }
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid };
        scroll.SizeChanged += (_, _) => grid.Width = Math.Max(4 * 250, scroll.ViewportWidth > 0 ? scroll.ViewportWidth : scroll.ActualWidth);
        return WithSelectBar(scroll, "active");
    }

    private static long NextLocalHour(long now)
    {
        var local = Clock.ToLocal(now);
        var next = local.Date.AddHours(local.Hour + 1);
        return Clock.FromLocal(next.Date == local.Date ? next : local.Date.AddHours(23).AddMinutes(59));
    }
    private sealed class UniformGrid4 : UniformGrid
    {
        public UniformGrid4() { Columns = 4; Rows = 1; VerticalAlignment = VerticalAlignment.Top; }
    }

    private Border BoardCard(Item item, long now)
    {
        if (item.Tab == Tab.TASKS)
            return DeckTaskCard(CardLayouts.Rows, item, now, TaskBadge(item, always: InPendingList), InPendingList, mini: true);
        var body = Ui.Stack(Ui.Columns("Auto,*", CompletionCheck(item), TitleButton(item, 14.5)));
        if (TaskBadge(item, always: InPendingList) is { } badge) body.Children.Add(badge);
        var chips = new WrapPanel { Margin = new Thickness(25, 6, 0, 0) };
        bool asToday = InPendingList && !(item.Done && item.RepeatMode != "OFF");
        bool late = !asToday && !item.Done && item.DueAt is long d && d < now;
        if (asToday) chips.Children.Add(Chip(Clock.FormatDay(now), Ui.Res("InkSubtleBrush"), Ui.Res("NavSelectedBrush")));
        else if (item.DueAt is long due && (item.Done || Parts(item).DateTime)) chips.Children.Add(Chip(item.DueHasTime ? Clock.FormatTime(due) : Clock.FormatDay(due),
            late ? Ui.Res("DangerBrush") : Ui.Res("InkSubtleBrush"), late ? Ui.Res("DangerSoftBrush") : Ui.Res("NavSelectedBrush")));
        foreach (var tag in TagList(item, now, InPendingList)) chips.Children.Add(tag);
        if (item.Tab == Tab.LEARN && item.Progress > 0) chips.Children.Add(Chip($"{item.Progress}%", Ui.Res("AccentInkBrush"), Ui.Res("AccentSoftBrush")));
        if (chips.Children.Count > 0) body.Children.Add(chips);
        if (!string.IsNullOrWhiteSpace(item.Notes))
        {
            var note = Ui.Sub(item.Notes.Trim().Replace('\n', ' ')); note.Margin = new Thickness(25, 6, 0, 0); note.MaxHeight = 36; body.Children.Add(note);
        }
        if (DoneFlow.Strip(DoneFlow.Key(item)) is { } strip) body.Children.Add(strip);
        body.Children.Add(ItemActions(item));
        var card = Ui.Card(body);
        card.CornerRadius = new CornerRadius(12); card.Padding = new Thickness(12, 10, 12, 10); card.Margin = new Thickness(0, 0, 0, 8);
        if (!WorkspaceUi.ButtonsLeft) card.ContextMenu = ItemMenu(item);
        card.ToolTip = "Click the name to edit · checkbox changes completion";
        return DoneFlow.Track(card, DoneFlow.Key(item));
    }

    private static Border Chip(string text, Brush foreground, Brush background)
    {
        var tag = Ui.Tag(text, foreground, background); tag.CornerRadius = new CornerRadius(8);
        tag.Padding = new Thickness(7, 2, 7, 2); tag.Margin = new Thickness(0, 0, 6, 4); return tag;
    }
    private static Brush PriorityInk(Priority priority) => priority switch
    {
        Priority.URGENT => Ui.Res("DangerBrush"), Priority.HIGH => Ui.Res("AmberBrush"), _ => Ui.Res("InkSubtleBrush"),
    };

    private const string TableCols = "36,*,160,130,100,Auto";
    private UIElement TableBody(List<Item> shown, long now)
    {
        var rows = new StackPanel();
        bool tasks = _tab == Tab.TASKS;
        if (!tasks)
        {
            var head = Ui.Columns(TableCols, new Border(), Caption("Task"), Caption("Due"), Caption("Repeat"), Caption("Priority"), new Border { Width = 72 });
            head.Margin = new Thickness(12, 0, 12, 0); head.Height = 34;
            rows.Children.Add(new Border { BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 0, 0, 1), Child = head });
        }
        foreach (var group in Groups(shown, now))
        {
            var label = Ui.Text($"{group.Label} · {group.Items.Count}", 12.5, FontWeights.SemiBold, group.Key == "overdue" ? Ui.Res("DangerBrush") : Ui.Res("InkSubtleBrush"));
            label.Margin = new Thickness(48, 12, 0, 6); rows.Children.Add(label);
            foreach (var item in group.Items)
                rows.Children.Add(tasks ? TaskCardFor(item, now, TaskBadge(item, always: InPendingList), InPendingList) : TableRow(item, now));
        }
        var box = new Border
        {
            Background = Ui.Res("NavBrush"), BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 0, 0, 6), Child = rows, VerticalAlignment = VerticalAlignment.Top, MinWidth = tasks ? 0 : 760,
        };
        var scroll = new ScrollViewer { Content = box, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = tasks ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) };
        return WithSelectBar(scroll, _doneView ? "done" : "active");
    }
    private static TextBlock Caption(string text) => Ui.Text(text.ToUpperInvariant(), 11.5, FontWeights.SemiBold, Ui.Res("InkHintBrush"), wrap: false);

    private Border TableRow(Item item, long now)
    {
        var title = Ui.Stack(TitleButton(item));
        if (TaskBadge(item, always: InPendingList) is { } badge) title.Children.Add(badge);
        var tags = new WrapPanel();
        if (PendingWord(item, now, InPendingList) is { } word) tags.Children.Add(Outline(word));
        if (item.Tab == Tab.LEARN && !string.IsNullOrWhiteSpace(item.Topic)) tags.Children.Add(Outline(item.Topic!));
        if (item.Personal) tags.Children.Add(Outline("personal"));
        if (item.SnoozedUntil is long snooze && snooze > now) tags.Children.Add(Outline("snoozed " + Clock.FormatTime(snooze)));
        if (tags.Children.Count > 0) title.Children.Add(tags);
        if (DoneFlow.Strip(DoneFlow.Key(item)) is { } strip) { strip.Margin = new Thickness(0, 4, 0, 6); title.Children.Add(strip); }
        bool asToday = InPendingList && !(item.Done && item.RepeatMode != "OFF");
        bool late = !asToday && !item.Done && item.DueAt is long d && d < now;
        var due = Ui.Mono(asToday ? Clock.ToLocal(now).ToString("ddd d MMM", CultureInfo.InvariantCulture)
            : item.DueAt is long dd && (item.Done || Parts(item).DateTime) ? (item.DueHasTime ? Clock.ToLocal(dd).ToString("ddd d MMM ", CultureInfo.InvariantCulture) + Clock.FormatTime(dd)
            : Clock.ToLocal(dd).ToString("ddd d MMM", CultureInfo.InvariantCulture)) : "—", 12.5, late ? Ui.Res("DangerBrush") : Ui.Res("InkSubtleBrush"));
        var repeat = Ui.Text(Recurrence.Label(item) ?? "—", 13, color: Ui.Res("InkSubtleBrush"), wrap: false);
        bool showPriority = Parts(item).Priority && AppState.Current.Phone.ShowPriority(item.Priority, item.Tab);
        var priority = Ui.Text(showPriority && item.Priority is Priority p ? PriorityNames.Label(p) : "—", 13,
            color: item.Priority is Priority pr ? PriorityInk(pr) : Ui.Res("InkSubtleBrush"), wrap: false);
        var grid = Ui.Columns(TableCols, CompletionCheck(item), title, due, repeat, priority, ItemActions(item));
        grid.Margin = new Thickness(12, 0, 12, 0);
        var row = new Border { MinHeight = 48, Background = Brushes.Transparent, BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = grid, ToolTip = item.Notes.Length > 0 ? item.Notes : null };
        row.MouseEnter += (_, _) => row.Background = Ui.Res("HoverBrush");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        if (!WorkspaceUi.ButtonsLeft) row.ContextMenu = ItemMenu(item);
        return DoneFlow.Track(row, DoneFlow.Key(item));
    }
    private static Border Outline(string text) => new()
    {
        BorderBrush = Ui.Res("InverseSubBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = Ui.Text(text, 11.5, color: Ui.Res("InkSubtleBrush"), wrap: false),
    };

    private UIElement TileBody(List<Item> shown, long now)
    {
        var stack = new StackPanel();
        foreach (var group in Groups(shown, now))
        {
            var body = new StackPanel();
            body.Children.Add(Ui.Text(group.Label, 18, FontWeights.ExtraBold, group.Key == "overdue" ? Ui.Res("DangerBrush") : Ui.Res("InkBrush")));
            foreach (var item in group.Items)
                body.Children.Add(_tab == Tab.TASKS ? TaskCardFor(item, now, TaskBadge(item, always: InPendingList), InPendingList)
                    : TimelineRow(item, now, TaskFind.HeadingIsToday(group.Key)));
            var tile = Ui.Tile(body, padding: 20); tile.Margin = new Thickness(0, 0, 0, 14); stack.Children.Add(tile);
        }
        return WithSelectBar(Ui.Scroll(stack), _doneView ? "done" : "active");
    }

    private UIElement TimelineRow(Item item, long now, bool headingIsToday = false)
    {
        // Today's Pending shows no time (2.38). The heading says today's date when the rows are grouped by day; under
        // another sort (priority, name, day added…) the heading is not a date, so the row says it itself.
        bool asToday = InPendingList && !(item.Done && item.RepeatMode != "OFF");
        var time = Ui.Text(!asToday && item.DueAt is long d && item.DueHasTime && (item.Done || Parts(item).DateTime) ? Clock.FormatTime(d) : "—", 15, FontWeights.ExtraBold, wrap: false);
        time.Width = 64;
        var mid = Ui.Stack(TitleButton(item, 15));
        if (TaskBadge(item, always: InPendingList) is { } badge) mid.Children.Add(badge);
        var meta = new List<string>();
        if (asToday && !headingIsToday) meta.Add(TaskFind.TodayLabel(now));
        if (PendingWord(item, now, InPendingList) is { } word) meta.Add(word);
        if (Parts(item).Repeat && Recurrence.Label(item) is string repeat) meta.Add("repeats " + repeat.ToLowerInvariant());
        if (item.Tab == Tab.LEARN && !string.IsNullOrWhiteSpace(item.Platform)) meta.Add(item.Platform!);
        if (item.Progress > 0) meta.Add($"{item.Progress}%");
        if (item.Tab == Tab.TASKS && AddedText(item, now) is { Length: > 0 } addedOn) meta.Add(addedOn);
        if (!string.IsNullOrWhiteSpace(item.Notes)) meta.Add(item.Notes.Trim().Replace('\n', ' '));
        if (meta.Count > 0) mid.Children.Add(Ui.Sub(string.Join(" · ", meta)));
        if (DoneFlow.Strip(DoneFlow.Key(item)) is { } strip) mid.Children.Add(strip);
        UIElement priority = item.Priority is Priority p && Parts(item).Priority && AppState.Current.Phone.ShowPriority(p, item.Tab)
            ? Ui.Pill(PriorityNames.Label(p), PriorityInk(p), p == Priority.URGENT ? Ui.Res("DangerSoftBrush") : p == Priority.HIGH ? Ui.Res("AmberSoftBrush") : Ui.Res("NavSelectedBrush"), 12, FontWeights.Bold)
            : new Border();
        var grid = Ui.Columns("Auto,Auto,*,Auto,Auto", time, CompletionCheck(item), mid, priority, ItemActions(item));
        return DoneFlow.Track(new Border
        {
            BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 12, 4, 12),
            Margin = new Thickness(0, 10, 0, 0), Child = grid, Background = Brushes.Transparent,
            ContextMenu = WorkspaceUi.ButtonsLeft ? null : ItemMenu(item),
        }, DoneFlow.Key(item));
    }

    private static void EditLatest(Item item)
    {
        var current = AppState.Current.Item(item.Id);
        if (current == null || current.DeletedAt != null) { App.Current.Main.Snack("This task is no longer available."); return; }
        ItemEditor.Edit(current);
    }
    // Click the name to edit; design A (round 3) also shows the small pencil after it.
    private static Button TitleButton(Item item, double size = 14, bool pencil = true)
    {
        var button = WorkspaceUi.Link($"edit-task-{item.Id}", "Edit task " + item.Title, item.Title, () => EditLatest(item), size,
            item.Done || DoneFlow.IsBusy(DoneFlow.Key(item)), pencil: pencil && WorkspaceUi.ButtonsLeft,
            part: item.Tab == Tab.TASKS ? TextStyleRules.TaskName : null, listHex: ListHex(item));
        if (WorkspaceUi.ButtonsLeft) button.ToolTip = "Click the name to edit";
        return button;
    }
    /// <summary>The colour of the list a task is in, for "The list's colour" in Text styles (step 6).</summary>
    private static string? ListHex(Item item) => item.Tab == Tab.TASKS && item.ListId is long id && TextLook.Active
        ? AppState.Current.Settings.TaskLists.FirstOrDefault(l => l.Id == id)?.Color
        : null;
    private static CheckBox CompletionCheck(Item item)
    {
        // Ticked while counting down; unticking then is the Undo (approved M1).
        var check = WorkspaceUi.Identify(Ui.Check(item.Done || DoneFlow.IsBusy(DoneFlow.Key(item)), done => Toggle(item, done)), $"complete-task-{item.Id}",
            (item.Done ? "Mark active: " : "Mark done: ") + item.Title);
        check.Click += (_, e) => e.Handled = true;
        if (!Parts(item).Checkbox) check.Visibility = Visibility.Collapsed;   // phone: Card details → checkbox off
        return check;
    }
    /// <summary>
    /// The actions beside a task's name. Design A, Tasks (2.38, Round 6 option A): every action is its own coloured
    /// icon on the row — Done · Snooze · Move to today · Open link · Delete — with no ⋯ and no popup. Elsewhere:
    /// Snooze, Delete and ⋯ (round 3). None while the countdown runs — Undo is there instead.
    /// </summary>
    private static StackPanel RowActions(Item item, bool asToday = false, bool deck = false)
    {
        if (item.Tab == Tab.TASKS && (deck || WorkspaceUi.ButtonsLeft))
        {
            var icons = WorkspaceUi.InlineIcons($"task-row-actions-{item.Id}", "Task actions", ItemMenu(item, asToday, deck),
                action => $"task-{action["task-action-".Length..]}-{item.Id}");
            icons.Margin = new Thickness(2, 0, 8, 0);
            return icons;
        }
        var row = WorkspaceUi.Identify(Ui.Row(), $"task-row-actions-{item.Id}", "Task actions");
        row.Margin = new Thickness(2, 0, 8, 0);
        int minutes = AppState.Current.Phone.SnoozeMinutes;
        foreach (var action in TaskWorkspaceRules.RowActions(item.Done, item.DueAt != null, DoneFlow.IsBusy(DoneFlow.Key(item))))
            row.Children.Add(action switch
            {
                TaskWorkspaceRules.RowSnooze => WorkspaceUi.RowIcon($"task-snooze-{item.Id}", $"Snooze {minutes} min: {item.Title}", Glyphs.Snooze, () => Snooze(item), "indigo", false),
                TaskWorkspaceRules.RowDelete => WorkspaceUi.RowIcon($"task-delete-{item.Id}", $"Delete (to the Bin for 30 days): {item.Title}", Glyphs.Delete, () => Delete(item), "red", false),
                _ => WorkspaceUi.More($"task-menu-{item.Id}", "More options for " + item.Title, () => ItemMenu(item), false),
            });
        return row;
    }
    private static StackPanel ItemActions(Item item)
    {
        var edit = WorkspaceUi.Action($"task-pencil-{item.Id}", "Edit task " + item.Title, "✎", () => EditLatest(item));
        edit.MinWidth = 32;
        var more = WorkspaceUi.More($"task-menu-{item.Id}", "More options for " + item.Title, () => ItemMenu(item),
            round: item.Tab == Tab.TASKS && WorkspaceUi.ButtonsLeft);
        return Ui.Row(edit, more);
    }
    /// <summary>
    /// Tick: the phone's Move-to-Done countdown, then the green tick (approved M1–M4). Untick in Done: slide back.
    /// Unticking during the countdown is the Undo; nothing is saved until the countdown ends.
    /// </summary>
    internal static void Toggle(Item item, bool isChecked)
    {
        var state = AppState.Current;
        var key = DoneFlow.Key(item);
        if (!isChecked && DoneFlow.IsPending(key)) { DoneFlow.Cancel(key); return; }
        var before = state.Item(item.Id);
        if (before == null || before.DeletedAt != null || before.Done == isChecked) return;
        if (isChecked)
        {
            int delay = state.Phone.DelaySec(before.Tab);
            DoneFlow.Complete(key, delay, () =>
            {
                var current = state.Item(item.Id);
                if (current == null || current.DeletedAt != null || current.Done) return;
                var message = state.Complete(current);
                // With a countdown the Undo already happened on the card; a repeat still says when it returns.
                if (delay == 0 || state.Item(item.Id) is { Done: false } || message.Contains("returns", StringComparison.OrdinalIgnoreCase))
                    App.Current.Main.Snack(message, () => { state.Upsert(current); DoneFlow.MarkGlow(key); });
            });
        }
        else DoneFlow.Revive(key, () =>
        {
            var current = state.Item(item.Id);
            if (current == null || current.DeletedAt != null || !current.Done) return;
            state.Revive(current);
            App.Current.Main.Snack("Back to Active", () => state.Upsert(current));
        });
    }

    /// <summary>A completion checkbox for item rows outside this view (Buy cards, Today Hub).</summary>
    internal static CheckBox DoneCheck(Item item, string tip)
    {
        var check = Ui.Check(item.Done || DoneFlow.IsBusy(DoneFlow.Key(item)), on => Toggle(item, on), tip);
        WorkspaceUi.Identify(check, $"complete-task-{item.Id}", tip + ": " + item.Title);
        check.Click += (_, e) => e.Handled = true;   // compact rows have no ⋯ menu, so their checkbox always stays
        return check;
    }
    private static void Snooze(Item item)
    {
        var state = AppState.Current;
        var current = state.Item(item.Id);
        if (current == null || current.DeletedAt != null) return;
        state.Snooze(current, state.Phone.SnoozeMinutes);
        App.Current.Main.Snack($"Snoozed {state.Phone.SnoozeMinutes} min", () => state.Upsert(current));
    }
    private static void Delete(Item item)
    {
        var current = AppState.Current.Item(item.Id);
        if (current == null || current.DeletedAt != null) return;
        // The phone's Delete style (approved S3): Undo snackbar, or a confirm first.
        if (AppState.Current.Phone.ConfirmDelete(current.Tab) && !Ui.Confirm($"Move \"{current.Title}\" to the Bin?")) return;
        AppState.Current.SoftDelete(new[] { current });
        App.Current.Main.Snack("Moved to the Bin", () => AppState.Current.Upsert(current));
    }
    /// <summary>
    /// 2.43: Copy to or Remove from Today's Pending. Only the reference changes: the task stays in its own list
    /// (or in Un-grouped), and it is the same task in both places.
    /// </summary>
    internal static void SetPending(Item item, bool on)
    {
        var state = AppState.Current;
        var current = state.Item(item.Id);
        if (current == null || current.DeletedAt != null || current.Tab != Tab.TASKS) { App.Current.Main.Snack("This task is no longer available."); return; }
        var lists = state.Settings.TaskLists;
        if (TaskLists.InPending(current, lists) == on) return;
        if (on) PendingListId();
        string home = TaskLists.NameOf(TaskLists.HomeIdOf(current, lists), lists);
        state.Upsert(on ? TaskLists.AddToPending(current, lists, state.Now) : TaskLists.RemoveFromPending(current, lists));
        App.Current.Main.Snack(on ? $"Copied to {TaskLists.PendingName} as a reference. The task stays in {home}."
            : $"Removed from {TaskLists.PendingName} only. The task stays in {home}.", () => state.Upsert(current));
    }

    /// <summary>The word a row shows about Today's Pending: "Carried over" inside it, "In Today's Pending" everywhere else.</summary>
    internal static string? PendingWord(Item item, long now, bool pendingView)
    {
        if (item.Tab != Tab.TASKS) return null;
        var lists = AppState.Current.Settings.TaskLists;
        if (pendingView) return TaskLists.CarriedOver(item, lists, now) ? "Carried over" : null;
        return TaskLists.InPending(item, lists) ? "In " + TaskLists.PendingName : null;
    }

    internal static ContextMenu ItemMenu(Item item, bool asToday = false, bool deck = false)
    {
        var state = AppState.Current;
        if ((deck || WorkspaceUi.ButtonsLeft) && item.Tab == Tab.TASKS)
        {
            var panel = WorkspaceUi.RoundMenu("task-action-panel");
            var current = state.Item(item.Id) ?? item;
            if (current.DeletedAt != null) return panel;
            foreach (var code in TaskWorkspaceRules.TaskMenuActions(current.Done, current.DueAt != null,
                !string.IsNullOrWhiteSpace(current.Url), DoneFlow.IsBusy(DoneFlow.Key(current)), asToday,
                TaskLists.InPending(current, state.Settings.TaskLists)))
            {
                var (name, glyph, tone) = code switch
                {
                    TaskWorkspaceRules.MenuPendingAdd => ("Copy to Today's Pending", Glyphs.Bell, "green"),
                    TaskWorkspaceRules.MenuPendingRemove => ("Remove from Today's Pending (the task stays in its list)", Glyphs.BellOff, "amber"),
                    TaskWorkspaceRules.MenuMove => ("Move to another list…", Glyphs.MoveToList, "blue"),
                    TaskWorkspaceRules.MenuDone => ("Done", Glyphs.Check, "green"),
                    TaskWorkspaceRules.MenuActive => ("Back to Active", Glyphs.Back, "green"),
                    TaskWorkspaceRules.RowSnooze => ($"Snooze {state.Phone.SnoozeMinutes} min", Glyphs.Snooze, "indigo"),
                    TaskWorkspaceRules.MenuToday => ("Move to today", Glyphs.Calendar, "orange"),
                    TaskWorkspaceRules.MenuLink => ("Open link", Glyphs.Link, "sky"),
                    _ => ("Delete (to the Bin)…", Glyphs.Delete, "red"),
                };
                panel.Items.Add(WorkspaceUi.MenuIconAction("task-action-" + code.ToLowerInvariant(), name, glyph, tone,
                    () =>
                    {
                        var latest = state.Item(item.Id);
                        if (latest == null || latest.DeletedAt != null || DoneFlow.IsBusy(DoneFlow.Key(latest))) return;
                        switch (code)
                        {
                            case TaskWorkspaceRules.MenuDone: Toggle(latest, true); break;
                            case TaskWorkspaceRules.MenuActive: Toggle(latest, false); break;
                            case TaskWorkspaceRules.RowSnooze: if (!latest.Done && latest.DueAt != null) Snooze(latest); break;
                            case TaskWorkspaceRules.MenuToday:
                                if (latest.Done) break;
                                state.Upsert(DesktopViews.MoveToTodayAt(latest, state.Now, state.Phone.DueMinuteOfDay));
                                App.Current.Main.Snack("Moved to today", () => state.Upsert(latest));
                                break;
                            case TaskWorkspaceRules.MenuLink:
                                if (!string.IsNullOrWhiteSpace(latest.Url)) InstallInfo.OpenUrl(latest.Url);
                                break;
                            case TaskWorkspaceRules.MenuPendingAdd: SetPending(latest, true); break;
                            case TaskWorkspaceRules.MenuPendingRemove: SetPending(latest, false); break;
                            case TaskWorkspaceRules.MenuMove: MoveTaskWindow.Open(latest); break;
                            case TaskWorkspaceRules.RowDelete: Delete(latest); break;
                        }
                    }, separated: code == TaskWorkspaceRules.RowDelete));
            }
            return panel;
        }
        var menu = new ContextMenu();
        void Add(string header, Action action) { var entry = new MenuItem { Header = header }; entry.Click += (_, e) => { e.Handled = true; action(); }; menu.Items.Add(entry); }
        // Round 3 (design A): the name is the way to edit, so the menu has no Edit line.
        if (!WorkspaceUi.ButtonsLeft) Add("Edit…", () => EditLatest(item));
        Add(item.Done ? "Back to Active" : "Done", () => Toggle(item, !item.Done));
        if (!item.Done && item.DueAt != null) Add($"Snooze {state.Phone.SnoozeMinutes} min", () => Snooze(item));
        if (!item.Done) Add("Move to today", () =>
        {
            var current = state.Item(item.Id);
            if (current == null || current.DeletedAt != null) return;
            state.Upsert(DesktopViews.MoveToTodayAt(current, state.Now, state.Phone.DueMinuteOfDay));
            App.Current.Main.Snack("Moved to today", () => state.Upsert(current));
        });
        if (!string.IsNullOrWhiteSpace(item.Url)) Add("Open link", () => InstallInfo.OpenUrl(item.Url!));
        if (item.Tab == Tab.TASKS)
        {
            // 2.43: the reference in Today's Pending, and the task's own list.
            bool referenced = TaskLists.InPending(state.Item(item.Id) ?? item, state.Settings.TaskLists);
            menu.Items.Add(new Separator());
            Add(referenced ? "Remove from Today's Pending" : "Copy to Today's Pending", () => SetPending(item, !referenced));
            Add("Move to another list…", () => MoveTaskWindow.Open(item));
        }
        menu.Items.Add(new Separator()); Add("Delete (to the Bin)…", () => Delete(item));
        return menu;
    }
    private static List<UIElement> TagList(Item item, long now, bool pendingView = false)
    {
        var tags = new List<UIElement>();
        // 2.43: "In Today's Pending" on a task shown in its own list, "Carried over" inside Today's Pending.
        if (PendingWord(item, now, pendingView) is { } word)
            tags.Add(WorkspaceUi.Identify(pendingView ? Ui.Tag(word, Ui.Res("AmberBrush"), Ui.Res("AmberSoftBrush"))
                : Ui.Tag(word, Ui.Res("BlueBrush"), Ui.Res("BlueSoftBrush")), $"task-pending-tag-{item.Id}", word));
        var phone = AppState.Current.Phone;
        var parts = phone.Card(item.Tab);
        // Priority chip: Medium only when the phone shows it (approved S6); all chips follow Card details (S5).
        if (parts.Priority && phone.ShowPriority(item.Priority, item.Tab))
        {
            if (Ui.PriorityTag(item.Priority) is Border priority) tags.Add(priority);
            else if (item.Priority == Priority.MEDIUM) tags.Add(Ui.Tag("Medium", Ui.Res("BlueBrush"), Ui.Res("BlueSoftBrush")));
        }
        if (parts.Repeat && Recurrence.Label(item) is string repeat) tags.Add(Ui.Tag("↻ " + repeat, Ui.Res("AccentInkBrush"), Ui.Res("AccentSoftBrush")));
        if (parts.AlertType && AlertChip(item, phone) is { } alertChip) tags.Add(alertChip);
        if (item.Personal) tags.Add(Ui.Tag("🔒 Personal", Ui.Res("InkSubtleBrush"), Ui.Res("NavSelectedBrush")));
        if (item.AlertType == "OFF") tags.Add(Ui.Tag("🔕 Muted", Ui.Res("InkSubtleBrush"), Ui.Res("NavSelectedBrush")));
        if (item.SnoozedUntil is long snooze && snooze > now) tags.Add(Ui.Tag("💤 " + Clock.FormatTime(snooze), Ui.Res("AmberBrush"), Ui.Res("AmberSoftBrush")));
        return tags;
    }
    /// <summary>The phone's reminder-type chip: Alarm or Ring (Notify gets none), icon or text, in the phone's colours.</summary>
    private static Border? AlertChip(Item item, PhonePrefs phone)
    {
        char? letter = item.AlertType.Contains('A') ? 'A' : item.AlertType.Contains('R') ? 'R' : null;
        if (letter is not char l) return null;
        var color = (Color)ColorConverter.ConvertFromString(phone.AlertColor(item.Tab, l));
        string text = phone.AlertStyle(item.Tab) == "TEXT" ? (l == 'A' ? "Alarm" : "Ring") : (l == 'A' ? "⏰" : "🔊");
        var tag = Ui.Tag(text, new SolidColorBrush(color), new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B)));
        tag.ToolTip = l == 'A' ? "Alarm" : "Ring";
        return tag;
    }
    private static WrapPanel Tags(Item item, long now)
    {
        var row = new WrapPanel(); foreach (var tag in TagList(item, now)) row.Children.Add(tag); return row;
    }

    /// <param name="asToday">2.38: the card is shown inside Today's Pending, so its date reads today's, without a time.</param>
    internal static Border ItemCard(Item item, long now, bool showList = false, Button? taskBadge = null, bool asToday = false)
    {
        var state = AppState.Current;
        bool left = WorkspaceUi.ButtonsLeft;
        bool round = left && item.Tab == Tab.TASKS;
        StackPanel? rowActions = null;
        var titleRow = new WrapPanel();
        titleRow.Children.Add(TitleButton(item, 15));
        // Step 6: Buttons side Right puts Undo and the row's actions at the right edge of the card.
        StackPanel? rightSide = left && WorkspaceUi.ButtonsRight ? Ui.Row() : null;
        if (left)
        {
            // Round 3: Undo and the row's actions sit on the same row, beside the name.
            var actionHost = (Panel?)rightSide ?? titleRow;
            if (DoneFlow.Strip(DoneFlow.Key(item)) is { } chip) actionHost.Children.Add(chip);
            rowActions = RowActions(item, asToday);
            actionHost.Children.Add(rowActions);
        }
        foreach (var tag in TagList(item, now, asToday)) titleRow.Children.Add(tag);
        var mid = Ui.Stack(titleRow);
        if (taskBadge != null) mid.Children.Add(taskBadge);
        var meta = new List<string>();
        bool returns = item.Done && item.RepeatMode != "OFF";
        // Today's Pending: every card reads today's date, without a time. The stored due date is not changed.
        asToday = asToday && item.Tab == Tab.TASKS && !returns;
        var due = asToday ? TaskFind.TodayLabel(now) : Ui.DueText(item.DueAt, item.DueHasTime, now);
        if (due.Length > 0 && (asToday || item.Done || Parts(item).DateTime)) meta.Add((returns ? "Returns " : "") + due);
        if (item.Tab == Tab.SHOP)
        {
            if (ShopLists.QtySegment(item) is string quantity) meta.Add(quantity);
            if (!string.IsNullOrWhiteSpace(item.ShopName)) meta.Add("🏪 " + item.ShopName);
            if (ShopLists.ParseNum(item.Price) is double price && price > 0) meta.Add("₹" + price.ToString("#,##0.##", CultureInfo.InvariantCulture));
            if (showList) meta.Add("📋 " + (ShopLists.ListIdOf(item, state.Settings.ShopLists) is long lid ? state.List(lid)?.Name : "Unsorted"));
            if (item.ReturnAt is long returnAt) meta.Add("back " + Clock.FormatDay(returnAt));
        }
        if (item.Tab == Tab.LEARN)
        {
            if (!string.IsNullOrWhiteSpace(item.Platform)) meta.Add(item.Platform!);
            if (!string.IsNullOrWhiteSpace(item.Topic)) meta.Add(item.Topic!);
            if (item.Progress > 0) meta.Add($"{item.Progress}%");
            if (item.HoursSpent > 0) meta.Add($"{item.HoursSpent:0.#} h");
        }
        if (!round && item.Tab == Tab.TASKS && AddedText(item, now) is { Length: > 0 } addedOn) meta.Add(addedOn);
        if (!string.IsNullOrWhiteSpace(item.Notes)) meta.Add(item.Notes.Trim().Replace('\n', ' '));
        if (meta.Count > 0)
        {
            var text = Ui.Sub(string.Join("  ·  ", meta));
            // Red when overdue; Coloured text off (step 6) keeps it plain. Text styles → Task details can set its own colour.
            if (!asToday && !item.Done && item.DueAt is long d && d < now && item.Tab != Tab.SHOP && TextLook.Meaning(Ui.Res("DangerBrush")) is { } late)
                text.Foreground = late;
            if (item.Tab == Tab.TASKS) TextLook.Apply(text, TextStyleRules.TaskMeta, 12.5, ListHex(item));
            mid.Children.Add(WorkspaceUi.Identify(text, $"task-meta-{item.Id}", text.Text));
        }
        if (round && AddedText(item, now) is { Length: > 0 } added)
            mid.Children.Add(WorkspaceUi.Identify(TextLook.Apply(Ui.Text(added, 12.5, color: TextLook.Meaning(Ui.Res("SuccessBrush"), Ui.Res("InkSubtleBrush"))),
                TextStyleRules.TaskMeta, 12.5, ListHex(item)), $"task-added-{item.Id}", added));
        if (item.Tab == Tab.LEARN && item.Progress > 0) mid.Children.Add(new ProgressBar
        {
            Value = item.Progress, Maximum = 100, Height = 4, Margin = new Thickness(0, 5, 0, 0), Foreground = Ui.Res("AccentBrush"),
            Background = Ui.Res("NavSelectedBrush"), BorderThickness = new Thickness(0),
        });
        if (!left && DoneFlow.Strip(DoneFlow.Key(item)) is { } strip) mid.Children.Add(strip);
        if (rightSide != null) rightSide.VerticalAlignment = VerticalAlignment.Top;
        var card = rightSide != null ? Ui.Card(Ui.Columns("Auto,*,Auto", CompletionCheck(item), mid, rightSide))
            : left ? Ui.Card(Ui.Columns("Auto,*", CompletionCheck(item), mid))
            : Ui.Card(Ui.Columns("Auto,*,Auto", CompletionCheck(item), mid, ItemActions(item)));
        WorkspaceUi.Identify(card, $"task-card-{item.Id}", item.Title);
        if (!round) card.ContextMenu = ItemMenu(item);
        if (round && rowActions != null) WorkspaceUi.WatchActionVisibility(card, rowActions);
        if (item.Personal) card.BorderBrush = Ui.Res("AccentSoftBrush");
        return DoneFlow.Track(card, DoneFlow.Key(item));
    }
}
