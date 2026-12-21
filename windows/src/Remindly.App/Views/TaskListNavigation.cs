using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    private TaskNavigationState _navigation = new();

    // Step 6 (IKeepsPlace): when the look changes, the rebuilt page continues from this page's place.
    private sealed record Kept(TaskNavigationState Navigation, TaskPageMemory Memory, string Scope, bool AlsoPending);

    /// <summary>The user's own choice for "Also add to Today's Pending": the one held aside while that list is open.</summary>
    private bool AlsoPendingChoice => _alsoPendingForced ? _alsoPendingOwn : _alsoPending.IsChecked == true;

    public object Place()
    {
        var memory = ReadMemory();
        _navigation.Remember(memory);
        return new Kept(_navigation, memory, _searchScope, AlsoPendingChoice);
    }

    public void TakePlace(object place)
    {
        if (place is not Kept kept) return;
        _navigation = kept.Navigation;
        _searchScope = kept.Scope;
        // The quick-add draft comes back with the choice made for it, not with the Settings default (2.43).
        _alsoPendingForced = false;
        _alsoPending.IsChecked = kept.AlsoPending;
        RestoreMemory(kept.Memory);
    }
    private readonly StackPanel _breadcrumbs = Ui.Row();
    private readonly StackPanel _rootTabs = Ui.Row();
    private readonly StackPanel _statusTabs = Ui.Row();
    private readonly WorkspaceSearchBox _search = new();
    private readonly TextBox _quick = new();
    private readonly ComboBox _destination = new() { DisplayMemberPath = "Label", MinWidth = 150, MaxWidth = 220 };
    private readonly TextBlock _addTo = Ui.Sub("");
    // 2.43: beside Add — the new task is also shown in Today's Pending. Starts as Settings → Tasks & lists says.
    private readonly CheckBox _alsoPending = WorkspaceUi.Identify(new CheckBox
    {
        Content = "Also add to " + TaskLists.PendingName, VerticalAlignment = VerticalAlignment.Center,
        ToolTip = "Shown there as a reference: the task stays in its own list, and Done in one place is Done in both",
    }, "quick-task-also-pending", "Also add to Today's Pending");
    private bool _alsoPendingForced, _alsoPendingOwn;
    private readonly ComboBox _sort = new() { Width = 110 };
    private readonly Border _composer = new();
    private readonly Dictionary<long, Button> _listButtons = new();
    // 2.38 (Round 6, option A): the open list's actions as coloured icons beside its name, instead of ⋯.
    private readonly StackPanel _listIcons = WorkspaceUi.Identify(Ui.Row(), "current-list-icons", "Actions for this list");
    private Button _primaryButton = null!, _editListButton = null!, _listMoreButton = null!, _addButton = null!, _shareButton = null!;
    private RadioButton _listsTab = null!, _allTab = null!, _activeTab = null!, _doneTab = null!;
    private bool _ready, _restoring;
    private long _renderGeneration;
    private long? _focusListOnReturn;
    private TaskPageMemory? _restoreView;
    private string _destinationSignature = "";
    private sealed record DestinationChoice(long? Id, string Label);
    // Round 3 (approved 12 Dec 2026), design A: every button on the left, the list's name is its edit control,
    // and messages show in a strip under the buttons. The page is rebuilt when the design changes.
    private readonly bool _left = WorkspaceUi.ButtonsLeft;
    private readonly ContentControl _messageHost = new()
    { Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _titlePencil = Ui.Glyph(Glyphs.Edit, 15, Ui.Res("InkHintBrush"));
    private Button _titleButton = null!;
    // Round 3, step 4 (design A): one search for lists and tasks, Sort and Filter. The Sort and Filter choices
    // are kept for the session, across pages and designs; they start again when Remindly starts.
    // Step 6: until a sort is picked, the page uses the defaults from Settings → Tasks & lists.
    private static string _listType = TaskFind.TypeAll;
    private static string? _listSortPick, _taskSortPick;
    private static bool _taskSortPicked;
    private static string _listSort => TaskFind.EffectiveListSort(_listSortPick, AppState.Current.Settings.DefaultListSort);
    private static string? _taskSort => TaskFind.ChosenTaskSort(_taskSortPick, _taskSortPicked, AppState.Current.Settings.DefaultTaskSort);
    private static bool _listReversed, _taskReversed;
    private static string _taskPriority = TaskFind.PriorityAny, _taskDue = TaskFind.DueAny;
    private string _searchScope = TaskFind.ScopeAll;
    private Button _sortButton = null!, _filterButton = null!;
    private readonly WrapPanel _scopeRow = new() { Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, RadioButton> _scopeChips = new();

    /// <summary>Design A's Tasks page: the round-3 search, Sort and Filter apply here.</summary>
    private bool Finding => _left && _tab == Tab.TASKS;
    private bool Searching => Finding && _search.Text.Trim().Length > 0;

    public ContentControl? MessageHost => _left ? _messageHost : null;

    public TaskLocation CurrentLocation => _tab == Tab.TASKS ? _navigation.Current : TaskLocation.AllTasks;
    private bool HasCommandFilter => _tab == Tab.TASKS && CurrentLocation.QuickView != AllView;
    private long? TaskListForNew => _tab == Tab.TASKS && CurrentLocation.IsInsideList ? CurrentLocation.ListId : null;
    private TaskList? CurrentList => TaskLists.Live(AppState.Current.Settings.TaskLists)
        .FirstOrDefault(l => l.Id == CurrentLocation.ListId);
    /// <summary>True while Un-grouped is open: the tasks without a list (2.43). It has no record, so no name to edit.</summary>
    private bool InUngrouped => _tab == Tab.TASKS && CurrentLocation.IsInsideList && CurrentLocation.ListId == TaskLists.UngroupedId;

    /// <summary>Today's Pending, created the first time a task needs it.</summary>
    public static long PendingListId()
    {
        var state = AppState.Current;
        if (TaskLists.Pending(state.Settings.TaskLists) is { } list) return list.Id;
        state.UpdateSettings(s => TaskLists.EnsurePending(s, state.Now));
        return TaskLists.Pending(state.Settings.TaskLists)?.Id ?? TaskLists.PendingId;
    }

    /// <summary>"Added Tue, 08 Dec, 19:05" — the day the task was created; editing never changes it.</summary>
    internal static string AddedText(Item item, long now) =>
        // Step 6 (design A): Settings → Tasks & lists → Show the day a task was added.
        item.CreatedAt <= 0 || (TextLook.Active && !AppState.Current.Settings.ShowAddedDay) ? "" : "Added " +
        (Clock.ToLocal(item.CreatedAt).Year == Clock.ToLocal(now).Year ? Clock.FormatDay(item.CreatedAt) : Clock.FormatDate(item.CreatedAt)) +
        ", " + Clock.FormatTime(item.CreatedAt);

    private Button _overviewTaskButton = null!;
    // 2.44 (round 8, screen 4): lists inside lists. The branches that are open on the Tasks page, for this session.
    private static readonly HashSet<long> _openBranches = new();
    /// <summary>Where a list's card stands on the page: its level, its arrow, and what the card says about the tree.</summary>
    private sealed record CardPlace(int Depth = 0, bool? Open = null, bool Gutter = false, string? Path = null, string? Inside = null);

    internal static void OpenBranch(long id) { if (id > 0) _openBranches.Add(id); }

    private void ToggleBranch(long id)
    {
        if (!_openBranches.Remove(id)) _openBranches.Add(id);
        _restoreView = ReadMemory();
        _focusListOnReturn = id;
        Refresh();
    }

    /// <summary>The tasks that live in this list and in every list inside it.</summary>
    private static int TasksInAll(TaskTree tree, long id) =>
        ListMembers(id).Count + tree.Descendants(id).Sum(l => ListMembers(l.Id).Count);
    // Inside a Recursive list: the cycle, the progress of this cycle, the next reset and Reset now (2.32).
    private readonly TextBlock _recursiveText = Ui.Text("", 13);
    private readonly Border _recursiveBanner = new() { Visibility = Visibility.Collapsed };
    // 2.45 (round 8, screen 1): the alarm strip on Today's Pending — the gap, the next ring, Change, Pause for today.
    private readonly Border _alarmStrip = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _alarmHead = Ui.Text("", 13.5, FontWeights.SemiBold);
    private readonly TextBlock _alarmSub = Ui.Sub("");
    private Button _alarmPause = null!, _alarmShow = null!;

    private void BuildAlarmStrip()
    {
        var change = WorkspaceUi.Identify(Ui.Btn("Change", () => App.Current.Main.OpenAlertSettings(),
            "Settings › Alerts: the gap between rings, the hours and what happens the next day"), "pending-alarm-change", "Change the alarm");
        _alarmPause = WorkspaceUi.Identify(Ui.Btn("Pause for today", () =>
        {
            var state = AppState.Current;
            bool stopped = PendingAlarm.Stopped(state.Settings.PendingAlarm, state.Now);
            state.ChangePendingAlarm(s => stopped ? PendingAlarm.Resume(s, state.Now) : PendingAlarm.Stop(s, state.Now));
            App.Current.Main.Snack(stopped ? "The alarm is on again for today." : PendingAlarm.StoppedMessage(state.Settings.PendingAlarm));
        }, "No more rings today, on this PC and on the phone. It starts again tomorrow."), "pending-alarm-pause", "Pause for today");
        _alarmShow = WorkspaceUi.Identify(Ui.Btn("Show the alarm", () =>
            {
                long now = AppState.Current.Now;
                if (App.Reminders is { } reminders) reminders.ShowPendingAlarm(now, sample: true);
                else new PendingAlarmWindow(now, 0, sample: true).Show();
            },
            "Shows the alarm card now, for the tasks that are pending. Nothing is changed."), "pending-alarm-show", "Show the alarm");
        _alarmSub.TextWrapping = TextWrapping.Wrap;
        var words = Ui.Stack(WorkspaceUi.Identify(_alarmHead, "pending-alarm-head", "Alarm"), WorkspaceUi.Identify(_alarmSub, "pending-alarm-sub", "Next ring"));
        words.Margin = new Thickness(8, 0, 12, 0);
        words.VerticalAlignment = VerticalAlignment.Center;
        var row = new WrapPanel();
        var bell = Ui.Glyph(Glyphs.Bell, 16, Ui.Res("AccentInkBrush"));
        bell.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(bell);
        row.Children.Add(words);
        foreach (var button in new[] { change, _alarmPause, _alarmShow })
        { button.Margin = new Thickness(0, 0, 8, 0); button.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(button); }
        _alarmStrip.Child = row;
        _alarmStrip.Padding = new Thickness(10, 8, 10, 8);
        _alarmStrip.Margin = new Thickness(0, 0, 0, 12);
        _alarmStrip.CornerRadius = new CornerRadius(8);
        _alarmStrip.BorderThickness = new Thickness(1);
        _alarmStrip.BorderBrush = Ui.Res("BorderBrush");
        _alarmStrip.Background = Ui.Res("AccentSoftBrush");
        WorkspaceUi.Identify(_alarmStrip, "pending-alarm-strip", "Today's Pending alarm");
    }

    /// <summary>Writes the alarm strip again from the clock (the next ring has passed). Nothing else is redrawn.</summary>
    public void RefreshAlarmStrip() => UpdateAlarmStrip(_tab == Tab.TASKS && InPendingList);

    private void UpdateAlarmStrip(bool show)
    {
        _alarmStrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var state = AppState.Current;
        var alarm = state.Settings.PendingAlarm;
        _alarmHead.Text = PendingAlarm.Head(alarm, state.Now);
        _alarmSub.Text = PendingAlarm.Sub(alarm, state.Now);
        bool stopped = PendingAlarm.Stopped(alarm, state.Now);
        _alarmPause.Content = stopped ? "Resume" : "Pause for today";
        System.Windows.Automation.AutomationProperties.SetName(_alarmPause, stopped ? "Resume" : "Pause for today");
        _alarmPause.Visibility = _alarmShow.Visibility = alarm.On ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The colour chosen for a list's name, or null for the theme's ink.</summary>
    internal static Brush? ListBrush(TaskList? list)
    {
        // Step 6: Settings → Appearance → Coloured text off draws every list name in the plain text colour.
        if (TextLook.Meaning(Brushes.Black) == null) return null;
        if (TaskListCycle.CleanColor(list?.Color) is not string hex) return null;
        try { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); brush.Freeze(); return brush; }
        catch (FormatException) { return null; }
    }

    internal static string RecursiveSummary(TaskList list, int done, int total, long now)
    {
        var next = TaskListCycle.NextBoundary(list, now);
        return $"{TaskListCycle.Label(list)} · resets at {TaskListCycle.TimeLabel(TaskListCycle.ResetMinuteOf(list))} · " +
            $"{done} of {total} done" + (next is long at ? " · Next reset: " + Clock.FormatDayTime(at) : "");
    }

    private void BuildWorkspaceChrome()
    {
        _breadcrumbs.Margin = new Thickness(0, 0, 0, 12);
        _primaryButton = WorkspaceUi.Identify(Ui.Primary("+ New task", CreateInScope), "workspace-new", "New task");
        _editListButton = WorkspaceUi.Identify(Ui.Btn("Edit list…", () => { if (CurrentList is { } list) TaskListEditor.Edit(list); }), "edit-current-list", "Edit current list");
        // Designs B, C and D: a ⋯ menu inside a list. Design A shows the same actions as icons beside the name (2.38).
        _listMoreButton = WorkspaceUi.More("current-list-menu", "More options for this list",
            () => CurrentList is { } list ? ListMenu(list, list.Id) : new ContextMenu());
        _listMoreButton.Margin = new Thickness(4, 0, 8, 0);
        // Share ▾ (2.25, design remindly-2.22.0.D1): one-click Copy lines, Choose items… and Share….
        _shareButton = WorkspaceUi.Identify(Ui.Btn("📤 Share ▾", () => { }, "Share or copy this list (Ctrl+Shift+C copies the full list)"),
            "share-current-list", "Share or copy this list");
        _shareButton.Click += (_, _) =>
        {
            try
            {
                var menu = ShareMenu();
                if (Finding) WorkspaceUi.ShowMenu(_shareButton, menu);
                else
                {
                    menu.PlacementTarget = _shareButton;
                    menu.Placement = PlacementMode.Bottom;
                    menu.IsOpen = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Share: the Share menu could not be opened", ex);
                App.Current.Main.Snack("The Share menu could not be opened. Nothing was changed.");
            }
        };
        // New task beside New list on the overview; with no list chosen it goes to Today's Pending.
        // Design A (round 3): New task is the main button everywhere, so it carries the accent colour here too.
        _overviewTaskButton = WorkspaceUi.Identify(Ui.Btn("+ New task", () => ItemEditor.New(Tab.TASKS),
            "New task — goes to Un-grouped unless you choose a list", _left ? "Primary" : ""), "workspace-new-task", "New task");
        _overviewTaskButton.Margin = new Thickness(0, 0, 8, 0);
        _title.TextWrapping = TextWrapping.NoWrap;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;

        // Inside a Recursive list: the tag, Reset now right beside it, then the cycle, this cycle's progress and the next reset.
        var resetNow = WorkspaceUi.Identify(Ui.Btn("↻ Reset now", () => { if (CurrentList is { } list) TaskListEditor.ResetNow(list); },
            "Every task of this list goes back to Active now"), "recursive-reset-now", "Reset now");
        resetNow.Margin = new Thickness(0, 0, 12, 0);
        var recursiveTag = Ui.Tag("↻ Recursive", Ui.Res("AccentInkBrush"), Ui.Res("CardBrush"));
        recursiveTag.Margin = new Thickness(0, 0, 10, 0);
        _recursiveText.VerticalAlignment = VerticalAlignment.Center;
        var recursiveRow = new WrapPanel();
        recursiveRow.Children.Add(WorkspaceUi.Identify(recursiveTag, "recursive-tag", "Recursive list"));
        recursiveRow.Children.Add(resetNow);
        recursiveRow.Children.Add(WorkspaceUi.Identify(_recursiveText, "recursive-summary", "Recursive list"));
        _recursiveBanner.Child = recursiveRow;
        _recursiveBanner.Padding = new Thickness(10, 8, 10, 8);
        _recursiveBanner.Margin = new Thickness(0, 0, 0, 12);
        _recursiveBanner.CornerRadius = new CornerRadius(8);
        _recursiveBanner.BorderThickness = new Thickness(1);
        _recursiveBanner.BorderBrush = Ui.Res("BorderBrush");
        _recursiveBanner.Background = Ui.Res("AccentSoftBrush");

        BuildAlarmStrip();

        string group = Guid.NewGuid().ToString("N");
        _listsTab = WorkspaceUi.Segment("view-lists", "Lists", group + "scope", () => { if (!_restoring) ShowTaskLists(); });
        _allTab = WorkspaceUi.Segment("view-all-tasks", "All tasks", group + "scope", () => { if (!_restoring) ShowAllTasks(); });
        _rootTabs.Children.Add(_listsTab); _rootTabs.Children.Add(_allTab);
        _activeTab = WorkspaceUi.Segment("filter-active", "Active", group + "status", () => SetDoneView(false));
        _doneTab = WorkspaceUi.Segment("filter-done", "Done", group + "status", () => SetDoneView(true));
        _statusTabs.Children.Add(_activeTab); _statusTabs.Children.Add(_doneTab);
        WorkspaceUi.Identify(_search, "workspace-search", "Search lists");
        _search.TextChanged += (_, _) => { if (_ready && !_restoring) { _restoreView = ReadMemory() with { Vertical = 0, Horizontal = 0 }; Refresh(); } };
        var clear = WorkspaceUi.Action("clear-search", "Clear search", "Clear", () => { _search.Clear(); _search.Focus(); });
        _sort.Items.Add("A–Z"); _sort.Items.Add("Recent"); _sort.SelectedIndex = 0;
        WorkspaceUi.Identify(_sort, "list-sort", "Sort lists");
        _sort.SelectionChanged += (_, _) => { if (_ready) Refresh(); };

        WorkspaceUi.Identify(_quick, "quick-task-title", "New task title");
        _quick.MinWidth = 80;
        _quick.TextChanged += (_, _) => ValidateQuickAdd();
        _quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { QuickAdd(); e.Handled = true; } };
        // Design A, Tasks: the words the check before adding would ask about are underlined while typing.
        if (_left && _tab == Tab.TASKS) SpellMarks.Attach(_quick);
        WorkspaceUi.Identify(_destination, "quick-task-list", "Choose destination list");
        _destination.SelectionChanged += (_, _) => ValidateQuickAdd();
        _addButton = WorkspaceUi.Identify(Ui.Btn("Add task", QuickAdd), "quick-task-add", "Add task");
        _composer.Margin = new Thickness(0, 0, 0, 12);
        _alsoPending.IsChecked = AppState.Current.Settings.AddToPendingDefault;
        _alsoPending.Visibility = _tab == Tab.TASKS ? Visibility.Visible : Visibility.Collapsed;

        BuildVoiceControls();
        BuildPalette();
        if (_left) LayoutLeft(clear); else LayoutClassic(clear);
    }

    /// <summary>The layout of designs B, C and D (and of A before round 3): actions top right, messages at the bottom.</summary>
    private void LayoutClassic(Button clear)
    {
        SetDock(_breadcrumbs, Dock.Top);
        Children.Add(_breadcrumbs);
        var actions = Ui.Row(_shareButton, _editListButton, _listMoreButton, _overviewTaskButton, _primaryButton);
        SetDock(actions, Dock.Right);
        var heading = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 14) };
        heading.Children.Add(actions);
        heading.Children.Add(Ui.Stack(_title, _count));
        SetDock(heading, Dock.Top);
        Children.Add(heading);
        SetDock(_recursiveBanner, Dock.Top);
        Children.Add(_recursiveBanner);
        SetDock(_alarmStrip, Dock.Top);
        Children.Add(_alarmStrip);
        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var child in new FrameworkElement[] { _rootTabs, _statusTabs, _search, clear, _sort })
        { child.Margin = new Thickness(0, 0, 10, 5); toolbar.Children.Add(child); }
        SetDock(toolbar, Dock.Top); Children.Add(toolbar);
        var destinationArea = Ui.Stack(_destination, _addTo);
        destinationArea.Margin = new Thickness(10, 0, 10, 0);
        _alsoPending.Margin = new Thickness(0, 0, 10, 0);
        _composer.Child = Ui.Columns("*,Auto,Auto,Auto", _quick, destinationArea, _alsoPending, _addButton);
        _composer.Padding = new Thickness(10);
        _composer.BorderThickness = new Thickness(1);
        _composer.BorderBrush = Ui.Res("BorderBrush");
        _composer.Background = Ui.Res("CardBrush");
        _composer.CornerRadius = new CornerRadius(8);
        SetDock(_composer, Dock.Top); Children.Add(_composer);
    }

    /// <summary>
    /// Round 3, design A: search, then the name (click it to edit the list) with ⋯ beside it, then one row of
    /// buttons on the left, the message strip directly under them, the quick-add box with Add right after it.
    /// </summary>
    private void LayoutLeft(Button clear)
    {
        void Top(FrameworkElement element) { SetDock(element, Dock.Top); Children.Add(element); }
        // Step 6: Settings → Appearance → Buttons side. Right moves every row of buttons, the message with its
        // Undo, and the icons beside a name to the right edge; names and text stay where they are.
        var side = WorkspaceUi.Side;
        bool right = WorkspaceUi.ButtonsRight;
        _messageHost.HorizontalAlignment = side;
        _scopeRow.HorizontalAlignment = side;
        var searchRow = _searchMic != null ? Ui.Row(_search, _searchMic, clear) : Ui.Row(_search, clear);
        if (_searchMic != null) _searchMic.Margin = new Thickness(0, 0, 8, 0);
        searchRow.HorizontalAlignment = side;
        _search.Width = 380;
        _search.Margin = new Thickness(0, 0, 8, 0);
        searchRow.Margin = new Thickness(0, 0, 0, 10);
        Top(searchRow);
        Top(_breadcrumbs);

        _titlePencil.Margin = new Thickness(8, 0, 0, 0);
        _titleButton = WorkspaceUi.Action("edit-current-list-name", "Edit this list", Ui.Columns("*,Auto", _title, _titlePencil),
            () => { if (CurrentList is { } list && TaskWorkspaceRules.ListNameEditable(list, AppState.Current.Settings.TaskLists)) TaskListEditor.Edit(list); });
        _titleButton.Padding = new Thickness(0);
        var nameRow = new DockPanel { LastChildFill = false };
        SetDock(_titleButton, Dock.Left); nameRow.Children.Add(_titleButton);
        // 2.38: no ⋯ here — Share, Copy, Pin, Reset now and Delete are icons beside the name.
        _listIcons.Margin = new Thickness(8, 0, 0, 0);
        SetDock(_listIcons, right ? Dock.Right : Dock.Left); nameRow.Children.Add(_listIcons);
        // A long list name is cut with "…" so the icons beside it stay in view.
        SizeChanged += (_, _) => _titleButton.MaxWidth = Math.Max(160, ActualWidth - 260);
        var heading = Ui.Stack(nameRow, _count);
        heading.Margin = new Thickness(0, 0, 0, 12);
        WorkspaceUi.WatchActionVisibility(heading, _listIcons);
        Top(heading);

        // Step 4: Sort and Filter in the same row (they replace the small A–Z / Recent box of the other designs).
        _sortButton = WorkspaceUi.Identify(Ui.Btn("Sort ▾", () => { }, "Choose the order"), "workspace-sort", "Sort");
        _sortButton.Click += (_, _) => OpenMenu(_sortButton, SortMenu, "Sort");
        _filterButton = WorkspaceUi.Identify(Ui.Btn("Filter ▾", () => { }, "Show only some lists or tasks"), "workspace-filter", "Filter");
        _filterButton.Click += (_, _) => OpenMenu(_filterButton, FilterMenu, "Filter");
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = side };
        foreach (var child in new FrameworkElement?[] { _overviewTaskButton, _primaryButton, _rootTabs, _statusTabs, _sortButton, _filterButton, _shareButton, _voiceButton })
        { if (child == null) continue; child.Margin = new Thickness(0, 0, 10, 6); bar.Children.Add(child); }
        Top(WorkspaceUi.Identify(bar, "workspace-actions", "Actions"));
        Top(_messageHost);
        if (VoiceOffered) { Top(_voiceBar); Top(_palette); }

        _quick.Width = 340;
        var add = new WrapPanel { HorizontalAlignment = side };
        // Add stays right after the box (round 3); the Today's Pending box follows it (2.43).
        foreach (var child in new FrameworkElement?[] { _quick, _destination, _addButton, _quickMic, _alsoPending, _addTo })
        { if (child == null) continue; child.Margin = new Thickness(0, 0, 8, 4); child.VerticalAlignment = VerticalAlignment.Center; add.Children.Add(child); }
        _composer.Child = add;
        Top(_composer);
        Top(_recursiveBanner);
        Top(_alarmStrip);

        // While searching: Show — Lists and tasks / Lists only / Tasks only.
        var show = Ui.Sub("Show:");
        show.VerticalAlignment = VerticalAlignment.Center;
        show.Margin = new Thickness(0, 0, 10, 0);
        _scopeRow.Children.Add(show);
        string group = Guid.NewGuid().ToString("N") + "find";
        foreach (var (code, label) in TaskFind.Scopes)
        {
            var chip = WorkspaceUi.Segment("search-scope-" + code.ToLowerInvariant(), label, group,
                () => { if (!_restoring && _searchScope != code) { _searchScope = code; Refresh(); } });
            chip.Margin = new Thickness(0, 0, 8, 0);
            _scopeChips[code] = chip;
            _scopeRow.Children.Add(chip);
        }
        Top(WorkspaceUi.Identify(_scopeRow, "search-scope", "Show"));
    }

    /// <summary>
    /// Round 3, step 4 (design A): the Sort and Filter buttons say what is chosen; while a search is on, the page
    /// shows results only, so the list's own controls step aside until the search is cleared.
    /// </summary>
    private void UpdateFinding(TaskLocation location, bool tasks)
    {
        bool searching = Searching;
        bool choosing = tasks && !searching && (location.IsOverview || location.ShowTaskControls);
        _sortButton.Visibility = _filterButton.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        if (choosing)
        {
            bool forLists = location.IsOverview;
            string sort = forLists ? TaskFind.ListSortLabel(_listSort) : TaskFind.TaskSortLabel(_taskSort, AppState.Current.Phone.Sort(_tab));
            _sortButton.Content = $"Sort: {sort}{((forLists ? _listReversed : _taskReversed) ? " · reversed" : "")} ▾";
            _filterButton.Content = TaskFind.FilterLabel(forLists ? TaskFind.ListFilterCount(_listType)
                : TaskFind.TaskFilterCount(_taskPriority, _taskDue)) + " ▾";
        }
        _scopeRow.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (code, chip) in _scopeChips) chip.IsChecked = code == _searchScope;
        // Set on every refresh, so New list / New task come back when the search is cleared or a result is opened.
        _primaryButton.Visibility = searching && location.IsOverview ? Visibility.Collapsed : Visibility.Visible;   // New list; New task stays
        if (!searching) return;
        foreach (var hidden in new FrameworkElement[] { _rootTabs, _statusTabs, _shareButton, _composer, _recursiveBanner, _alarmStrip, _listMoreButton, _listIcons })
            hidden.Visibility = Visibility.Collapsed;
        _titleButton.IsHitTestVisible = _titleButton.Focusable = _titleButton.IsTabStop = false;
        _titleButton.ToolTip = null;
        _titlePencil.Visibility = Visibility.Collapsed;
        _title.ClearValue(TextBlock.ForegroundProperty);
    }

    private void SetDoneView(bool done)
    {
        if (_restoring || !_ready || _doneView == done) return;
        _doneView = done;
        _restoreView = ReadMemory() with { Vertical = 0, Horizontal = 0 };
        Refresh();
    }

    private TaskPageMemory ReadMemory()
    {
        var scroll = FindScroll(_body.Content as DependencyObject);
        return new(_search.Text, _doneView, scroll?.VerticalOffset ?? 0, scroll?.HorizontalOffset ?? 0,
            _quick.Text, (_destination.SelectedItem as DestinationChoice)?.Id);
    }

    private void RestoreMemory(TaskPageMemory memory)
    {
        _restoring = true;
        try { _search.Text = memory.Search; _doneView = memory.Done; _quick.Text = memory.Draft; }
        finally { _restoring = false; }
        _restoreView = memory;
    }

    private void Navigate(TaskLocation target)
    {
        if (_tab != Tab.TASKS) return;
        // Design A: a page opened by moving forward starts without a search; Back returns to the results.
        RestoreMemory(_left ? _navigation.GoWithoutSearch(target, ReadMemory()) : _navigation.Go(target, ReadMemory()));
        CommandView = target.QuickView;
        Refresh();
        SyncMenu();
    }

    /// <summary>Design A's menu marks Today's Pending while that list is open, so it follows every move between lists.</summary>
    private void SyncMenu()
    {
        if (_left && Application.Current?.MainWindow is MainWindow main) main.SyncShell();
    }

    public void ShowTaskLists() => Navigate(TaskLocation.Lists);
    public void ShowAllTasks() => Navigate(TaskLocation.AllTasks);
    public void OpenTaskList(long id) => Navigate(new TaskLocation(id));
    public void BackInTasks()
    {
        if (_tab != Tab.TASKS) return;
        var from = CurrentLocation;
        RestoreMemory(_navigation.Back(ReadMemory()));
        CommandView = CurrentLocation.QuickView;
        if (CurrentLocation.IsOverview && from.IsInsideList) _focusListOnReturn = from.ListId;
        Refresh();
        SyncMenu();
    }

    // Called before an ordinary refresh, including when Command Dark changes its sidebar filter.
    private void ReconcileNavigation()
    {
        if (_tab != Tab.TASKS) return;
        if (_design == Designs.Command && CurrentLocation.QuickView != CommandView)
            RestoreMemory(_navigation.Go(CommandView == AllView ? TaskLocation.Lists : new TaskLocation(-1, CommandView), ReadMemory()));
        // 2.43: list 0 is Un-grouped, a standing place again (2.38 to 2.41 sent it to Today's Pending).
        if (CurrentLocation.IsInsideList && CurrentLocation.ListId is > 0 && CurrentList == null)
        {
            RestoreMemory(_navigation.Go(TaskLocation.Lists, ReadMemory()));
            CommandView = AllView;
            App.Current.Main.Snack("This list is no longer available. Your tasks have not been deleted.");
        }
    }

    private void UpdateWorkspaceChrome(List<Item> scoped)
    {
        var location = CurrentLocation;
        bool tasks = _tab == Tab.TASKS;
        _restoring = true;
        try
        {
            _rootTabs.Visibility = tasks && location.ShowRootTabs ? Visibility.Visible : Visibility.Collapsed;
            _listsTab.IsChecked = location.IsOverview;
            _allTab.IsChecked = location.IsAllTasks;
            _statusTabs.Visibility = location.ShowTaskControls ? Visibility.Visible : Visibility.Collapsed;
            _activeTab.Content = $"Active  {scoped.Count(i => !i.Done)}";
            _doneTab.Content = $"Done  {scoped.Count(i => i.Done)}";
            _activeTab.IsChecked = !_doneView; _doneTab.IsChecked = _doneView;
            // The count that just changed pops once (Android's count bump, approved M3).
            if (DoneFlow.TakePulse(out bool toDone)) DoneFlow.Pulse(toDone ? _doneTab : _activeTab);
            _primaryButton.Content = tasks && location.IsOverview ? "+ New list" : _tab == Tab.LEARN ? "+ New learning item" : "+ New task";
            System.Windows.Automation.AutomationProperties.SetName(_primaryButton, _primaryButton.Content.ToString());
            _overviewTaskButton.Visibility = tasks && location.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            // Round 6: protected lists keep Share and Copy in Fluent; their names still cannot be edited.
            bool editable = tasks && location.IsInsideList && TaskWorkspaceRules.ListNameEditable(CurrentList, AppState.Current.Settings.TaskLists);
            // 2.38: design A has no ⋯ beside the open list's name; its actions are the icons of _listIcons.
            _listMoreButton.Visibility = !_left && editable ? Visibility.Visible : Visibility.Collapsed;
            bool listIcons = _left && tasks && location.IsInsideList && CurrentList != null;
            _listIcons.Visibility = listIcons ? Visibility.Visible : Visibility.Collapsed;
            if (listIcons) WorkspaceUi.FillInlineIcons(_listIcons, ListMenu(CurrentList, CurrentList!.Id), action => "current-" + action);
            else _listIcons.Children.Clear();
            // Design A (round 3): the name itself opens the editor, so there is no separate Edit list… button.
            _editListButton.Visibility = editable && !_left ? Visibility.Visible : Visibility.Collapsed;
            if (_left)
            {
                _titleButton.IsHitTestVisible = _titleButton.Focusable = _titleButton.IsTabStop = editable;
                _titleButton.ToolTip = editable ? "Click the name to edit this list" : null;
                _titlePencil.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
                // The name's colour: the one chosen for Page titles in Text styles (step 6), else the list's own.
                var inList = tasks && location.IsInsideList ? CurrentList : null;
                if ((TextLook.OwnColour(TextStyleRules.Title, inList?.Color) ?? ListBrush(inList)) is { } nameColour) _title.Foreground = nameColour;
                else _title.ClearValue(TextBlock.ForegroundProperty);
                // New task is the main button; on the overview the scope button is "New list" and steps back.
                if (tasks && location.IsOverview) _primaryButton.ClearValue(StyleProperty);
                else _primaryButton.Style = (Style)Application.Current.Resources["Primary"];
            }
            bool recursive = tasks && location.IsInsideList && TaskListCycle.IsRecursive(CurrentList);
            _recursiveBanner.Visibility = recursive ? Visibility.Visible : Visibility.Collapsed;
            if (recursive) _recursiveText.Text = RecursiveSummary(CurrentList!, scoped.Count(i => i.Done), scoped.Count, AppState.Current.Now);
            UpdateAlarmStrip(tasks && InPendingList);
            _shareButton.Visibility = location.ShowTaskControls ? Visibility.Visible : Visibility.Collapsed;
            _sort.Visibility = tasks && location.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            _composer.Visibility = location.ShowTaskControls || (tasks && location.IsOverview) ? Visibility.Visible : Visibility.Collapsed;
            _search.Hint = Finding ? TaskFind.Hint : tasks ? TaskWorkspaceRules.SearchHint(location, TaskScopeTitle("Tasks")) : "Search learning items";
            bool inPending = InPendingList;
            _quick.ToolTip = inPending ? $"Add a task — it is saved in {TaskLists.UngroupedName} and shown here"
                : tasks && location.IsInsideList ? "Add a task to " + TaskScopeTitle("this list")
                : tasks ? "Add a task — with no list chosen it goes to " + TaskLists.UngroupedName : "Add a learning item";
            // Inside Today's Pending a new task is always shown there, so the box is ticked and cannot be changed.
            // The user's own choice is kept aside meanwhile and comes back when another list opens.
            if (tasks)
            {
                if (inPending && !_alsoPendingForced)
                {
                    _alsoPendingOwn = _alsoPending.IsChecked == true;
                    _alsoPendingForced = true;
                    _alsoPending.IsChecked = true;
                }
                else if (!inPending && _alsoPendingForced)
                {
                    _alsoPendingForced = false;
                    _alsoPending.IsChecked = _alsoPendingOwn;
                }
                _alsoPending.IsEnabled = !inPending;
            }
            _destination.Visibility = tasks && !location.IsInsideList && !location.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            _addTo.Visibility = _destination.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _addTo.Text = !tasks ? "Adds to Learn" : inPending ? $"Saved in {TaskLists.UngroupedName}, shown here"
                : location.IsInsideList ? "Adds to " + TaskScopeTitle("this list") : "Adds to " + TaskLists.UngroupedName;
            if (_left) UpdateFinding(location, tasks);
            PopulateDestinations();
            if (_restoreView is { } restore)
                _destination.SelectedItem = _destination.Items.Cast<DestinationChoice>().FirstOrDefault(c => c.Id == restore.Destination) ?? _destination.Items[0];
        }
        finally { _restoring = false; }
        _breadcrumbs.Children.Clear();
        _breadcrumbs.Visibility = tasks ? Visibility.Visible : Visibility.Collapsed;
        if (tasks)
        {
            if (location.IsInsideList || HasCommandFilter)
                _breadcrumbs.Children.Add(WorkspaceUi.Action("task-back", "Back to previous view (Alt+Left)", "← Back", BackInTasks));
            _breadcrumbs.Children.Add(WorkspaceUi.Link("crumb-tasks", "Tasks home", "Tasks", ShowTaskLists, 12));
            if (location.IsInsideList)
            {
                _breadcrumbs.Children.Add(Ui.Sub("  ›  "));
                _breadcrumbs.Children.Add(WorkspaceUi.Link("crumb-lists", "Back to Lists", "Lists", ShowTaskLists, 12));
                // 2.44: every list this one is inside, from the top level down; each opens its list.
                if (location.ListId is > 0)
                    foreach (var up in TaskTree.Of(AppState.Current.Settings.TaskLists).Path(location.ListId.Value).SkipLast(1))
                    {
                        long upId = up.Id;
                        _breadcrumbs.Children.Add(Ui.Sub("  ›  "));
                        var crumb = WorkspaceUi.Link($"crumb-list-{upId}", "Open list " + up.Name, up.Name, () => OpenTaskList(upId), 12);
                        crumb.MaxWidth = 220;
                        _breadcrumbs.Children.Add(crumb);
                    }
            }
            if (!location.IsOverview)
            {
                _breadcrumbs.Children.Add(Ui.Sub("  ›  "));
                var current = Ui.Sub(TaskScopeTitle(HasCommandFilter ? QuickViews.FirstOrDefault(v => v.Code == location.QuickView)?.Label ?? "Tasks" : "All tasks"));
                current.MaxWidth = 380; current.TextWrapping = TextWrapping.NoWrap; current.TextTrimming = TextTrimming.CharacterEllipsis;
                current.ToolTip = current.Text;
                _breadcrumbs.Children.Add(current);
            }
        }
        ValidateQuickAdd();
    }

    private void PopulateDestinations()
    {
        // 2.44: in tree order, each list with the lists it is inside ("Home › Kitchen").
        var tree = TaskTree.Of(AppState.Current.Settings.TaskLists);
        var lists = tree.Flat().Select(r => r.List).ToList();
        var signature = System.Text.Json.JsonSerializer.Serialize(lists.Select(l => new { l.Id, l.Name, l.ParentId }));
        if (_destinationSignature == signature && _destination.Items.Count > 0) return;
        var selected = (_destination.SelectedItem as DestinationChoice)?.Id;
        _destinationSignature = signature;
        _destination.Items.Clear();
        // No list chosen means Un-grouped (id null here). Today's Pending is not a place to store a task (2.43).
        _destination.Items.Add(new DestinationChoice(null, TaskLists.UngroupedName));
        foreach (var list in lists) _destination.Items.Add(new DestinationChoice(list.Id, tree.PathText(list.Id)));
        _destination.SelectedItem = _destination.Items.Cast<DestinationChoice>().FirstOrDefault(c => c.Id == selected) ?? _destination.Items[0];
    }

    private void ValidateQuickAdd()
    {
        if (!_ready || _addButton == null) return;
        _addButton.IsEnabled = _tab == Tab.TASKS
            ? TaskWorkspaceRules.QuickAddTarget(_quick.Text, CurrentLocation, (_destination.SelectedItem as DestinationChoice)?.Id,
                TaskLists.Live(AppState.Current.Settings.TaskLists).Select(l => l.Id), TaskLists.PendingId) != null
            : !string.IsNullOrWhiteSpace(_quick.Text);
    }

    private void CreateInScope()
    {
        if (_tab == Tab.TASKS && CurrentLocation.IsOverview) TaskListEditor.Create();
        else CreateTask();
    }

    private void CreateTask(long? dueAt = null) => ItemEditor.New(_tab, listId: TaskListForNew, dueAt: dueAt);

    public bool HandleWorkspaceShortcut(Key key, ModifierKeys modifiers, IInputElement? focused = null)
    {
        focused ??= Keyboard.FocusedElement;
        if (HandleVoiceShortcut(key, modifiers)) return true;
        if (modifiers == ModifierKeys.Control && key == Key.F) { _search.Focus(); _search.SelectAll(); return true; }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C && CurrentLocation.ShowTaskControls)
        { TaskShareActions.QuickCopy(ShareSource, TaskShareScope.All); return true; }
        if (_tab != Tab.TASKS) return false;
        if (modifiers == ModifierKeys.Control && key == Key.N) { CreateInScope(); return true; }
        if (HandleTaskKeys(key, modifiers, focused)) return true;
        if (modifiers == ModifierKeys.Alt && key == Key.Left && !CurrentLocation.IsOverview) { BackInTasks(); return true; }
        // Esc first clears the selected task cards (round 9c), so the selection is never lost to a step back.
        if (modifiers == ModifierKeys.None && key == Key.Escape && Picked.Count > 0 &&
            focused is not (TextBoxBase or ComboBox or ComboBoxItem or PasswordBox))
        { ClearPicked(); return true; }
        // Esc also goes back, except while typing or choosing in a box (those keep their own Esc).
        if (modifiers == ModifierKeys.None && key == Key.Escape && !CurrentLocation.IsOverview &&
            focused is not (TextBoxBase or ComboBox or ComboBoxItem or PasswordBox))
        { BackInTasks(); return true; }
        return false;
    }

    /// <summary>
    /// Design 12.3 C (approved 21 Dec 2026): D Done, T Move to today, M Move to another list, Del Delete — on the
    /// selected task cards, else on the card the keyboard is on; N goes to the Add a task box; Ctrl+Z is Undo; ? opens
    /// the shortcut sheet. Never while typing in a box or while the command palette is open.
    /// </summary>
    private bool HandleTaskKeys(Key key, ModifierKeys modifiers, IInputElement? focused)
    {
        if (!VoiceOffered || PaletteOpen || focused is TextBoxBase or ComboBox or ComboBoxItem or PasswordBox) return false;
        if (modifiers == ModifierKeys.Control && key == Key.Z) return App.Current.Main.TryUndo();
        if (key == Key.OemQuestion && modifiers is ModifierKeys.None or ModifierKeys.Shift) { ShortcutSheetWindow.Open(); return true; }
        if (modifiers != ModifierKeys.None) return false;
        if (key == Key.N && _composer.IsVisible) { _quick.Focus(); _quick.SelectAll(); return true; }
        if (TaskShortcuts.ActionFor(key.ToString()) is not { } action) return false;
        if (Picked.Count > 0) { Bulk(action); return true; }
        if (FocusedTask(focused) is { } task) { Bulk(action, new[] { task }); return true; }
        return false;
    }

    /// <summary>The task whose card holds the keyboard focus (its box, its name or one of its icons), if any.</summary>
    private static Item? FocusedTask(IInputElement? focused)
    {
        for (var node = focused as DependencyObject; node != null;
             node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement element && System.Windows.Automation.AutomationProperties.GetAutomationId(element) is { } id
                && id.StartsWith("task-card-", StringComparison.Ordinal) && long.TryParse(id["task-card-".Length..], out long itemId))
                return AppState.Current.Item(itemId) is { DeletedAt: null, Tab: Tab.TASKS } item ? item : null;
        }
        return null;
    }

    /// <summary>What Share ▾ works on: every task of the open page (both Active and Done), whatever the search box says.</summary>
    internal TaskShareSource ShareSource()
    {
        var state = AppState.Current;
        long now = state.Now;
        var view = HasCommandFilter ? CurrentLocation.QuickView : AllView;
        var scoped = ScopeToTaskList(state.LiveItems(_tab)).Where(i => i.Done || Matches(view, i, now));
        var name = TaskScopeTitle(view == AllView ? TabNames.Title(_tab) : QuickViews.First(v => v.Code == view).Label);
        return TaskShareSource.From(name, scoped, _tab, _tab == Tab.TASKS && CurrentLocation.IsInsideList);
    }

    /// <summary>Fluent's Share panel has six named icons. Actions with nothing to copy remain disabled.</summary>
    internal ContextMenu ShareMenu()
    {
        var source = ShareSource();
        // The approved panel belongs to Tasks. Learn keeps its existing Share menu.
        bool icons = Finding;
        var menu = icons ? WorkspaceUi.RoundMenu("share-icon-panel", 420) : new ContextMenu();
        void Add(string id, string title, string? right, bool enabled, Action action, string glyph, string tone)
        {
            MenuItem entry;
            if (icons)
            {
                entry = WorkspaceUi.MenuIconAction(id, title, glyph, tone, action, enabled, showName: true);
                entry.Width = 196;
                entry.InputGestureText = right ?? "";
                if (!string.IsNullOrEmpty(right)) entry.ToolTip = title + " · " + right;
            }
            else
            {
                entry = WorkspaceUi.Identify(new MenuItem { Header = title, InputGestureText = right ?? "", IsEnabled = enabled }, id, title);
                entry.Click += (_, e) => { e.Handled = true; action(); };
            }
            menu.Items.Add(entry);
        }
        int total = source.Items.Count, active = source.Count(done: false), done = source.Count(done: true);
        Add("share-copy-all", "Copy full list", "Ctrl+Shift+C", total > 0,
            () => TaskShareActions.QuickCopy(source, TaskShareScope.All), Glyphs.Copy, "teal");
        Add("share-copy-active", "Copy Active only", active.ToString(), active > 0,
            () => TaskShareActions.QuickCopy(source, TaskShareScope.Active), Glyphs.Tasks, "blue");
        Add("share-copy-done", "Copy Done only", done.ToString(), done > 0,
            () => TaskShareActions.QuickCopy(source, TaskShareScope.Done), Glyphs.Check, "green");
        Add("share-copy-names", "Copy item names only", null, total > 0,
            () => TaskShareActions.QuickCopy(source, TaskShareScope.All, namesOnly: true), Glyphs.Edit, "violet");
        if (!icons) menu.Items.Add(new Separator());
        Add("share-choose", "Choose items…", null, total > 0,
            () => TaskShareWindow.OpenFor(source, TaskShareScope.Custom), Glyphs.Tasks, "amber");
        Add("share-open", "Share…", "WhatsApp, e-mail", total > 0,
            () => TaskShareWindow.OpenFor(source, TaskShareScope.All), Glyphs.Share, "blue");
        return menu;
    }

    private IEnumerable<Item> ScopeToTaskList(IEnumerable<Item> items) => _tab == Tab.TASKS && CurrentLocation.IsInsideList
        ? TaskLists.Members(items, CurrentLocation.ListId!.Value, AppState.Current.Settings.TaskLists, AppState.Current.Now,
            AppState.Current.Settings.PendingDoneLeaves) : items;

    private string TaskScopeTitle(string fallback)
    {
        if (_tab != Tab.TASKS || HasCommandFilter || CurrentLocation.IsOverview) return fallback;
        return CurrentLocation.IsAllTasks ? "All tasks" : InUngrouped ? TaskLists.UngroupedName : CurrentList?.Name ?? fallback;
    }

    private void ReplaceBody(UIElement content)
    {
        // 2.46 (round 9, layout C): the list tree stays on the left of every Tasks page; a search has its own page.
        if (Deck == CardLayouts.Panes && !Searching) content = WithListPane(content);
        var memory = _restoreView ?? ReadMemory();
        _restoreView = null;
        var focus = _focusListOnReturn; _focusListOnReturn = null;
        long generation = ++_renderGeneration;
        _body.Content = content;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (generation != _renderGeneration) return;
            if (focus is long id && _listButtons.TryGetValue(id, out var button) && CurrentLocation.IsOverview) button.Focus();
            if (FindScroll(_body.Content as DependencyObject) is ScrollViewer scroll)
            { scroll.ScrollToVerticalOffset(memory.Vertical); scroll.ScrollToHorizontalOffset(memory.Horizontal); }
        });
    }

    private bool TryShowTaskLists(long now, string query)
    {
        if (_tab != Tab.TASKS || !CurrentLocation.IsOverview) return false;
        var state = AppState.Current;
        var lists = TaskLists.Live(state.Settings.TaskLists);
        // 2.38: a task without a list is shown in Today's Pending. If that list does not exist yet, it is created
        // right after this refresh (never inside it), and the refresh that follows shows the task there.
        if (TaskLists.NeedsPending(state.Data.Items, lists))
            Dispatcher.BeginInvoke(() => { if (TaskLists.NeedsPending(AppState.Current.Data.Items, AppState.Current.Settings.TaskLists)) PendingListId(); });
        _title.Text = "Tasks";
        _count.Text = $"{lists.Count} lists · {state.LiveItems(Tab.TASKS).Count(i => !i.Done)} active tasks";
        var cards = new StackPanel(); _listButtons.Clear();
        var pending = TaskLists.Pending(lists);
        // 2.46 (round 9): Two panes and Board draw the Tasks page themselves; Compact rows and Tiles draw each card.
        if (DeckOverview(lists, pending) is { } deck) { ReplaceBody(deck); return true; }
        // 2.44 (round 8, screen 4): the lists are a tree. The top level is shown; an arrow opens the lists inside a
        // list. Sort orders the lists of each level. A filter or a name search shows every match on one level, each
        // with the lists it is inside.
        var tree = TaskTree.Of(lists);
        List<TaskList> visible;
        bool filtered = false, flat;
        Func<IEnumerable<TaskList>, List<TaskList>> order;
        if (Finding)
        {
            // Round 3, step 4 (design A): Sort and Filter choose the order and the kind of list. A search has its
            // own results page (ShowSearchResults), so there is no query here.
            filtered = flat = TaskFind.ListFilterCount(_listType) > 0;
            order = set => TaskFind.SortLists(set.Select(l => Stat(l, lists)), _listSort, _listReversed, pending?.Id);
            visible = order(flat ? lists.Where(l => TaskFind.ListMatches(l, _listType)) : tree.Children(0));
            if (filtered) _count.Text += $" · {visible.Count} shown by the filter";
        }
        else
        {
            order = set =>
            {
                IEnumerable<TaskList> sorted = _sort.SelectedIndex == 1
                    ? set.OrderByDescending(l => l.Pinned).ThenByDescending(l => Stat(l, lists).LastChange)
                    : set.OrderByDescending(l => l.Pinned).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase);
                // Today's Pending is always the first card (LINQ ordering is stable, so the chosen sort holds for the rest).
                if (pending != null) sorted = sorted.OrderByDescending(l => l.Id == pending.Id);
                return sorted.ToList();
            };
            flat = query.Length > 0;
            visible = order(flat ? lists.Where(l => l.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) : tree.Children(0));
        }
        var branch = flat ? null : new Branch(tree, order, lists.Any(l => tree.HasChildren(l.Id)));
        // 2.43: Today's Pending and Un-grouped are always here, above the lists (round 8, screen 4).
        // A name search (designs B, C and D) matches Un-grouped on its own name, whatever Today's Pending does.
        var (showPending, showUngrouped) = TaskWorkspaceRules.StandingCards(
            pending != null && visible.Any(l => l.Id == pending.Id), Finding ? null : query);
        bool standing = showPending || showUngrouped;
        if (standing)
        {
            if (pending != null) visible = visible.Where(l => l.Id != pending.Id).ToList();
            var aligned = branch is { Nested: true } ? new CardPlace(Gutter: true) : null;
            cards.Children.Add(WorkspaceUi.Identify(Ui.Header("Always here"), "lists-standing-heading", "Always here"));
            if (showPending) cards.Children.Add(ListCard(pending!.Id, pending.Name, pending.Icon, pending, lists, pending, aligned));
            if (showUngrouped) cards.Children.Add(UngroupedCard(lists, pending, aligned));
        }
        AddListCards(cards, visible, lists, pending, standing, branch, tree);
        if (cards.Children.Count == 0)
        {
            if (filtered)
            {
                cards.Children.Add(Ui.EmptyState("No lists to show", "Clear the filters to see all lists."));
                cards.Children.Add(WorkspaceUi.Action("empty-clear-filters", "Clear filters", "Clear filters", ClearFilters));
            }
            else cards.Children.Add(Ui.EmptyState(query.Length > 0 ? "No matching lists" : "No task lists yet",
                query.Length > 0 ? "Clear the search to see all lists." : "Choose + New list to get started."));
        }
        ReplaceBody(Ui.Scroll(DeckGrouped(cards)));
        return true;
    }

    /// <summary>The counts a list's sort needs, and when the list or one of its tasks last changed.</summary>
    private static TaskFind.ListStat Stat(TaskList list, List<TaskList> lists)
    {
        var members = ListMembers(list.Id);
        return new TaskFind.ListStat(list, members.Count(i => !i.Done), members.Count(i => i.Done),
            Math.Max(list.UpdatedAt, members.Select(i => Math.Max(i.UpdatedAt, i.CreatedAt)).DefaultIfEmpty().Max()));
    }

    /// <summary>The card of Un-grouped: the tasks without a list. It has no record, so only Share and Copy (2.43).</summary>
    private FrameworkElement UngroupedCard(List<TaskList> lists, TaskList? pending, CardPlace? place = null) =>
        ListCard(TaskLists.UngroupedId, TaskLists.UngroupedName, "🗂", null, lists, pending, place);

    /// <summary>The tree as the Tasks page draws it: the lists inside a list in the chosen order, under an open arrow.</summary>
    private sealed record Branch(TaskTree Tree, Func<IEnumerable<TaskList>, List<TaskList>> Order, bool Nested);

    /// <summary>Pinned lists under their own heading above "All lists" (approved F7).</summary>
    /// <param name="standing">The overview showed "Always here" above: the lists below then always get their headings.</param>
    /// <param name="branch">The Tasks page's tree; null draws the lists on one level, each with the lists it is inside.</param>
    private void AddListCards(StackPanel cards, List<TaskList> ordered, List<TaskList> lists, TaskList? pending, bool standing = false,
        Branch? branch = null, TaskTree? tree = null)
    {
        tree ??= TaskTree.Of(lists);
        void Card(TaskList list, int depth)
        {
            int inside = tree.Descendants(list.Id).Count;
            var place = branch != null
                ? new CardPlace(depth, inside > 0 ? _openBranches.Contains(list.Id) : null, branch.Nested,
                    Inside: TaskTree.InsideSummary(inside, inside > 0 ? TasksInAll(tree, list.Id) : 0))
                : new CardPlace(Path: tree.InsideText(list.Id), Inside: TaskTree.InsideSummary(inside, inside > 0 ? TasksInAll(tree, list.Id) : 0));
            cards.Children.Add(ListCard(list.Id, list.Name, list.Icon, list, lists, pending, place));
            if (branch != null && place.Open == true)
                foreach (var kid in branch.Order(tree.Children(list.Id))) Card(kid, depth + 1);
        }
        bool sections = ordered.Any(l => l.Pinned) || standing, othersHeading = false;
        void Heading(string id, string text, bool pinned)
        {
            var label = Ui.Header(text);
            var row = pinned ? Ui.Row(Ui.Glyph(Glyphs.Pin, 12, Ui.Res("InkSubtleBrush")), new Border { Width = 6 }, label) : Ui.Row(label);
            row.Margin = new Thickness(2, cards.Children.Count == 0 ? 0 : 10, 0, 6);
            cards.Children.Add(WorkspaceUi.Identify(row, id, text));
        }
        if (sections && ordered.Any(l => l.Pinned)) Heading("lists-pinned-heading", "Pinned", true);
        foreach (var list in ordered)
        {
            if (sections && !list.Pinned && !othersHeading) { Heading("lists-all-heading", "All lists", false); othersHeading = true; }
            Card(list, 0);
        }
    }

    /// <summary>
    /// Round 3, step 4 (design A): one search for lists and tasks. Results from every list, grouped Lists and Tasks;
    /// the Show chips narrow them. Opening a result leaves the search, and Back returns to it.
    /// </summary>
    private void ShowSearchResults(long now, string query)
    {
        var state = AppState.Current;
        var lists = TaskLists.Live(state.Settings.TaskLists);
        var found = TaskFind.Search(query, _searchScope, lists, state.LiveItems(Tab.TASKS),
            unsortedHasTasks: ListMembers(TaskLists.UngroupedId).Count > 0);
        _title.Text = "Search";
        _title.ToolTip = null;
        _count.Text = $"Search results for “{query}” in lists and tasks";
        var cards = new StackPanel(); _listButtons.Clear();
        if (found.Nothing)
        {
            cards.Children.Add(Ui.EmptyState($"Nothing matches “{query}”", "No list or task has these words. Check the spelling or try a shorter word."));
            cards.Children.Add(WorkspaceUi.Action("empty-clear-search", "Clear search", "Clear search", () => _search.Clear()));
            ReplaceBody(Ui.Scroll(cards));
            return;
        }
        if (found.ListCount > 0)
        {
            cards.Children.Add(WorkspaceUi.Identify(Ui.Header($"Lists · {found.ListCount}"), "search-lists-heading", "Lists"));
            AddListCards(cards, found.Lists, lists, TaskLists.Pending(lists));
            if (found.Unsorted) cards.Children.Add(UngroupedCard(lists, TaskLists.Pending(lists)));
        }
        if (found.Tasks.Count > 0)
        {
            var heading = WorkspaceUi.Identify(Ui.Header($"Tasks · {found.Tasks.Count}"), "search-tasks-heading", "Tasks");
            if (cards.Children.Count > 0) heading.Margin = new Thickness(heading.Margin.Left, 14, heading.Margin.Right, heading.Margin.Bottom);
            cards.Children.Add(heading);
            foreach (var item in found.Tasks) cards.Children.Add(TaskCardFor(item, now, TaskBadge(item, always: true)));
        }
        ReplaceBody(WithSelectBar(Ui.Scroll(DeckGrouped(cards)), null));
    }

    // ───────────── Sort and Filter (round 6 icon chips, design A) ─────────────

    /// <summary>The Sort button's menu: list sorts on the overview, task sorts inside a list and in All tasks.</summary>
    internal ContextMenu SortMenu()
    {
        var menu = _left ? WorkspaceUi.RoundMenu("sort-icon-panel", 380) : new ContextMenu();
        bool forLists = CurrentLocation.IsOverview;
        menu.Items.Add(MenuCaption("Sort by"));
        if (forLists)
            foreach (var (code, label) in TaskFind.ListSorts)
                menu.Items.Add(MenuChoice("sort-list-" + code.ToLowerInvariant(), label, _listSort == code, () => { _listSortPick = code; Refresh(); }));
        else
        {
            string phone = AppState.Current.Phone.Sort(_tab), current = TaskFind.EffectiveTaskSort(_taskSort, phone);
            foreach (var (code, label) in TaskFind.TaskSortChoices(phone))
                menu.Items.Add(MenuChoice("sort-task-" + code.ToLowerInvariant(), label, current == code,
                    () => { _taskSortPick = code == TaskFind.TaskPhone ? null : code; _taskSortPicked = true; Refresh(); }));
        }
        menu.Items.Add(MenuDivider());
        menu.Items.Add(MenuCaption("Order"));
        bool reversed = forLists ? _listReversed : _taskReversed;
        void Order(bool value) { if (forLists) _listReversed = value; else _taskReversed = value; Refresh(); }
        menu.Items.Add(MenuChoice("sort-order-normal", forLists ? "A to Z · highest first" : "Normal order", !reversed, () => Order(false)));
        menu.Items.Add(MenuChoice("sort-order-reversed", "Reversed", reversed, () => Order(true)));
        return menu;
    }

    /// <summary>The Filter button's menu: list type on the overview; priority and due date for tasks.</summary>
    internal ContextMenu FilterMenu()
    {
        var menu = _left ? WorkspaceUi.RoundMenu("filter-icon-panel", 380) : new ContextMenu();
        bool forLists = CurrentLocation.IsOverview;
        if (forLists)
        {
            menu.Items.Add(MenuCaption("List type"));
            foreach (var (code, label) in TaskFind.ListTypes)
                menu.Items.Add(MenuChoice("filter-type-" + code.ToLowerInvariant(), label, _listType == code, () => { _listType = code; Refresh(); }));
        }
        else
        {
            menu.Items.Add(MenuCaption("Priority"));
            foreach (var (code, label) in TaskFind.PriorityFilters)
                menu.Items.Add(MenuChoice("filter-priority-" + code.ToLowerInvariant(), label, _taskPriority == code, () => { _taskPriority = code; Refresh(); }));
            menu.Items.Add(MenuCaption("Due date"));
            foreach (var (code, label) in TaskFind.DueFilters)
                menu.Items.Add(MenuChoice("filter-due-" + code.ToLowerInvariant(), label, _taskDue == code, () => { _taskDue = code; Refresh(); }));
        }
        menu.Items.Add(MenuDivider());
        var clear = MenuChoice("filter-clear", "Clear filters", false, ClearFilters);
        clear.IsEnabled = (forLists ? TaskFind.ListFilterCount(_listType) : TaskFind.TaskFilterCount(_taskPriority, _taskDue)) > 0;
        menu.Items.Add(clear);
        return menu;
    }

    private void ClearFilters()
    {
        _listType = TaskFind.TypeAll; _taskPriority = TaskFind.PriorityAny; _taskDue = TaskFind.DueAny;
        Refresh();
    }

    /// <summary>Back to the first-run choices (Name, the phone's task order, no filters). The choices last for the session.</summary>
    internal static void ResetSortAndFilter()
    {
        _listSortPick = null; _listReversed = false; _taskSortPick = null; _taskSortPicked = false; _taskReversed = false;
        _listType = TaskFind.TypeAll; _taskPriority = TaskFind.PriorityAny; _taskDue = TaskFind.DueAny;
    }

    private static MenuItem MenuCaption(string text) => WorkspaceUi.ButtonsLeft
        ? WorkspaceUi.MenuHeading(text)
        : new MenuItem { Header = text.ToUpperInvariant(), IsEnabled = false, FontSize = 11.5, FontWeight = FontWeights.SemiBold };

    private static Separator MenuDivider() => WorkspaceUi.ButtonsLeft
        ? new Separator { Width = 340, Height = 1, Margin = new Thickness(0, 6, 0, 6) }
        : new Separator();

    private static (string Glyph, string Tone) ChoiceIcon(string id) => id switch
    {
        "sort-list-name" or "sort-task-name" => (Glyphs.Edit, "sky"),
        "sort-list-active" => (Glyphs.Tasks, "teal"),
        "sort-list-progress" => (Glyphs.Check, "green"),
        "sort-list-newest" => (Glyphs.Calendar, "sky"),
        "sort-list-type" => (Glyphs.Repeat, "violet"),
        "sort-list-recent" or "sort-task-added" => (Glyphs.Clock, "teal"),
        "sort-task-phone" => (Glyphs.Phone, "blue"),
        "sort-task-due" => (Glyphs.Calendar, "blue"),
        "sort-task-priority" => (Glyphs.Pin, "amber"),
        "sort-order-normal" => (Glyphs.ChevronRight, "blue"),
        "sort-order-reversed" => (Glyphs.Back, "violet"),
        "filter-type-recursive" => (Glyphs.Repeat, "violet"),
        "filter-type-normal" => (Glyphs.Tasks, "teal"),
        "filter-priority-any" or "filter-priority-with" => (Glyphs.Pin, "amber"),
        "filter-due-any" or "filter-due-dated" => (Glyphs.Calendar, "sky"),
        "filter-due-undated" => (Glyphs.Clock, "neutral"),
        "filter-clear" => (Glyphs.Back, "neutral"),
        _ => (Glyphs.Tasks, "blue"),
    };

    private static MenuItem MenuChoice(string id, string title, bool chosen, Action action)
    {
        if (WorkspaceUi.ButtonsLeft)
        {
            var (glyph, tone) = ChoiceIcon(id);
            var chip = WorkspaceUi.MenuIconAction(id, title, glyph, tone, action, showName: true, selected: chosen);
            // Expose the filled choice as checked to screen readers. Clear filters remains an ordinary action.
            chip.IsCheckable = id != "filter-clear";
            return chip;
        }
        var entry = WorkspaceUi.Identify(new MenuItem { Header = title, IsChecked = chosen }, id, title);
        entry.Click += (_, e) => { e.Handled = true; action(); };
        return entry;
    }

    private void OpenMenu(Button owner, Func<ContextMenu> build, string what)
    {
        try
        {
            var menu = build();
            if (Finding) WorkspaceUi.ShowMenu(owner, menu);
            else
            {
                menu.PlacementTarget = owner;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Tasks: the {what} menu could not be opened", ex);
            App.Current.Main.Snack($"The {what} menu could not be opened. Nothing was changed.");
        }
    }

    /// <summary>One list as a card: name, counts, progress. Used by the overview and by the search results.</summary>
    private FrameworkElement ListCard(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending, CardPlace? place = null)
    {
        // 2.46 (round 9): Compact rows and Tiles have their own card; the code below is the Classic card.
        if (DeckListStyle != CardLayouts.Classic) return DeckListCard(DeckListStyle, id, name, icon, record, lists, pending, place);
        var members = ListMembers(id);
        int active = members.Count(i => !i.Done), done = members.Count(i => i.Done);
        // Designs B, C and D: ⋯ opens the list's menu. Design A (2.38, Round 6 option A): no ⋯ — the same actions are
        // coloured icons beside the name: Share · Copy · Pin · Reset now · Delete.
        var more = WorkspaceUi.More($"task-list-menu-{id}", "More options for " + name, () => ListMenu(record, id));
        StackPanel? icons = null;
        var nameRow = new WrapPanel();
        if (_left)
        {
            // Round 3: click the name to edit the list, ⋯ beside the name; a click anywhere else opens the list.
            var symbol = Ui.Text(TaskListIcons.Selected(icon), 16);
            symbol.Margin = new Thickness(0, 0, 8, 0);
            nameRow.Children.Add(symbol);
            if (TaskWorkspaceRules.ListNameEditable(record, lists))
            {
                var edit = WorkspaceUi.Link($"edit-task-list-{id}", "Edit list " + name, name, () => TaskListEditor.Edit(record!), 16,
                    pencil: true, color: ListBrush(record), part: TextStyleRules.ListName, listHex: record?.Color);
                edit.ToolTip = "Click the name to edit this list";
                nameRow.Children.Add(edit);
            }
            else nameRow.Children.Add(TextLook.Apply(Ui.Text(name, 16, FontWeights.SemiBold, ListBrush(record)), TextStyleRules.ListName, 16, record?.Color));
            icons = WorkspaceUi.InlineIcons($"task-list-icons-{id}", "Actions for " + name, ListMenu(record, id), action => $"{action}-{id}");
            icons.Margin = new Thickness(6, 0, 4, 0);
            // Buttons side Right (step 6): the icons go to the right edge of the card, before ›.
            if (!WorkspaceUi.ButtonsRight) nameRow.Children.Add(icons);
        }
        else nameRow.Children.Add(Ui.Text(TaskListIcons.Selected(icon) + "  " + name, 16, FontWeights.SemiBold, ListBrush(record)));
        if (TaskListCycle.IsRecursive(record))
        {
            var cycle = Ui.Sub("↻ Recursive · " + TaskListCycle.Label(record!));
            cycle.Margin = new Thickness(10, 2, 0, 0);
            nameRow.Children.Add(WorkspaceUi.Identify(cycle, $"task-list-recursive-{id}", "Recursive list"));
        }
        if (record?.Pinned == true)
        {
            var pin = Ui.Glyph(Glyphs.Pin, 13, Ui.Res("AccentBrush"));
            pin.Margin = new Thickness(8, 0, 0, 0);
            pin.ToolTip = "Pinned";
            WorkspaceUi.Identify(pin, $"task-list-pin-{id}", "Pinned");
            nameRow.Children.Add(pin);
        }
        if (record != null && pending?.Id == record.Id)
        {
            var tag = Ui.Sub("Default list · references to tasks in your lists");
            tag.Margin = new Thickness(10, 2, 0, 0);
            nameRow.Children.Add(WorkspaceUi.Identify(tag, "task-list-default-tag", "Default list"));
            // 2.45: the card says what the alarm does ("Alarm every 30 min", "Alarm is off").
            var alarm = Ui.Sub("🔔 " + PendingAlarm.Head(AppState.Current.Settings.PendingAlarm, AppState.Current.Now));
            alarm.Margin = new Thickness(10, 2, 0, 0);
            nameRow.Children.Add(WorkspaceUi.Identify(alarm, "task-list-alarm-tag", "Alarm"));
        }
        if (record == null && id == TaskLists.UngroupedId)
        {
            var tag = Ui.Sub("Tasks added without a list");
            tag.Margin = new Thickness(10, 2, 0, 0);
            nameRow.Children.Add(WorkspaceUi.Identify(tag, "task-list-ungrouped-tag", "Tasks added without a list"));
        }
        // 2.44: what the list holds ("2 lists inside · 7 tasks in all") and, on a one-level page, where it is.
        if (!string.IsNullOrEmpty(place?.Inside))
        {
            var tag = Ui.Sub("📁 " + place.Inside);
            tag.Margin = new Thickness(10, 2, 0, 0);
            nameRow.Children.Add(WorkspaceUi.Identify(tag, $"task-list-inside-{id}", place.Inside));
        }
        if (!string.IsNullOrEmpty(place?.Path))
        {
            var tag = Ui.Sub("in " + place.Path);
            tag.Margin = new Thickness(10, 2, 0, 0);
            nameRow.Children.Add(WorkspaceUi.Identify(tag, $"task-list-path-{id}", "Inside " + place.Path));
        }
        FrameworkElement counts, progress;
        TextBlock chevron;
        Grid row;
        ProgressBar Bar() => new()
        {
            Minimum = 0, Maximum = members.Count, Value = done, Height = 4,
            Foreground = Ui.Res("AccentBrush"), Background = Ui.Res("NavSelectedBrush"),
        };
        if (_left)
        {
            // 2.34.0: the progress bar sits under the list's name, on the left, with the counts right after it
            // (it was in its own column at the far right of the card). Only › stays at the right edge.
            counts = TextLook.Apply(Ui.Sub(members.Count == 0 ? "No tasks yet" : $"{done} of {members.Count} done · {active} active"), TextStyleRules.Tag, 12.5);
            var line = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0) };
            if (members.Count > 0)
            {
                var bar = Bar();
                bar.Width = 150; bar.Margin = new Thickness(0, 0, 10, 0); bar.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(bar);
            }
            line.Children.Add(counts);
            progress = WorkspaceUi.Identify(line, $"task-list-progress-{id}", "Progress of " + name);
            chevron = Ui.Sub("›");
            row = WorkspaceUi.ButtonsRight && icons != null
                ? Ui.Columns("*,Auto,Auto", Ui.Stack(nameRow, progress), icons, chevron)
                : Ui.Columns("*,Auto", Ui.Stack(nameRow, progress), chevron);
        }
        else
        {
            counts = Ui.Sub(members.Count == 0 ? "No tasks yet" : $"{active} active · {done} done");
            var block = Ui.Stack(Ui.Sub(members.Count == 0 ? "Empty list" : $"{done} of {members.Count} done"));
            block.Width = 150;
            if (members.Count > 0)
            {
                var bar = Bar();
                bar.Margin = new Thickness(0, 6, 0, 0);
                block.Children.Add(bar);
            }
            block.Margin = new Thickness(12, 0, 16, 0);
            progress = block;
            chevron = Ui.Sub($"{active} active   ›");
            row = Ui.Columns("*,Auto,Auto", Ui.Stack(nameRow, counts), progress, chevron);
        }
        Button open;
        Border card;
        if (_left)
        {
            // The Open button fills the whole card and lies under the text. Only the name and the action icons take
            // clicks themselves; every other part lets the click through, so anywhere else on the card opens the list.
            foreach (var passive in nameRow.Children.OfType<FrameworkElement>().Where(c => c is not Button && !ReferenceEquals(c, icons))
                .Append(counts).Append(progress).Append(chevron)) passive.IsHitTestVisible = false;
            open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name, new Border(), () => OpenTaskList(id));
            open.ToolTip = $"Open {name} — click anywhere on the card";
            row.Margin = new Thickness(12, 9, 12, 9);
            var layers = new Grid();
            layers.Children.Add(open);
            layers.Children.Add(row);
            card = Ui.Card(layers);
        }
        else
        {
            open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name, row, () => OpenTaskList(id));
            open.Padding = new Thickness(12, 9, 12, 9);
            card = Ui.Card(Ui.Columns("*,Auto", open, more));
        }
        open.MinHeight = 64;
        _listButtons[id] = open;
        card.Padding = new Thickness(0); card.Margin = new Thickness(0, 0, 0, 7);
        // Designs B, C and D: the right-hand progress column steps aside in a narrow window. In design A it is under the name.
        if (!_left) card.SizeChanged += (_, _) => progress.Visibility = card.ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
        else if (icons != null) WorkspaceUi.WatchActionVisibility(card, icons);
        return Levelled(card, place, id, name);
    }

    /// <summary>2.44: the arrow that shows or hides the lists inside a list, and one step to the right for each level.</summary>
    /// <param name="top">How far down the arrow sits, so it lines up with the middle of the card's first line.</param>
    private FrameworkElement Levelled(Border card, CardPlace? place, long id, string name, double top = 14)
    {
        if (place == null || (!place.Gutter && place.Depth == 0 && place.Open == null)) return card;
        FrameworkElement lead;
        if (place.Open is bool isOpen)
        {
            var arrow = WorkspaceUi.Action($"task-list-toggle-{id}", (isOpen ? "Hide" : "Show") + " the lists inside " + name,
                Ui.Text(isOpen ? "▾" : "▸", 15), () => ToggleBranch(id));
            arrow.ToolTip = isOpen ? "Hide the lists inside" : "Show the lists inside";
            arrow.Padding = new Thickness(0);
            arrow.HorizontalContentAlignment = HorizontalAlignment.Center;
            lead = arrow;
        }
        else lead = new Border();
        lead.Width = 28; lead.Height = 32;
        lead.VerticalAlignment = VerticalAlignment.Top;
        lead.Margin = new Thickness(0, top, 2, 0);
        var level = Ui.Columns("Auto,*", lead, card);
        level.Margin = new Thickness(Math.Min(place.Depth, 8) * 24, 0, 0, 0);
        return level;
    }

    internal static ContextMenu ListMenu(TaskList? record, long id)
    {
        if (WorkspaceUi.ButtonsLeft)
        {
            var icons = WorkspaceUi.RoundMenu("list-icon-panel");
            bool hasTasks = TaskShareSource.ForList(id).Items.Count > 0;
            icons.Items.Add(WorkspaceUi.MenuIconAction("list-share", "Share…", Glyphs.Share, "blue",
                () => TaskShareWindow.OpenFor(() => TaskShareSource.ForList(id), TaskShareScope.All), hasTasks));
            icons.Items.Add(WorkspaceUi.MenuIconAction("list-copy", "Copy full list", Glyphs.Copy, "teal",
                () => TaskShareActions.QuickCopy(() => TaskShareSource.ForList(id), TaskShareScope.All), hasTasks));
            // Protected lists expose no pin, reset or delete action, whether opened from a card or their heading.
            if (record == null || TaskLists.IsPending(record, AppState.Current.Settings.TaskLists)) return icons;
            icons.Items.Add(WorkspaceUi.MenuIconAction("list-pin", record.Pinned ? "Unpin list" : "Pin list", Glyphs.Pin, "amber",
                () => TaskListEditor.TogglePin(record)));
            // 2.44 (round 8, screen 4): a list can hold lists.
            icons.Items.Add(WorkspaceUi.MenuIconAction("list-sub", "New list inside this list", Glyphs.Add, "green",
                () => TaskListEditor.Create(record.Id)));
            icons.Items.Add(WorkspaceUi.MenuIconAction("list-move", "Move this list into another list…", Glyphs.MoveToList, "blue",
                () => MoveListWindow.Open(record)));
            if (TaskListCycle.IsRecursive(record))
                icons.Items.Add(WorkspaceUi.MenuIconAction("list-reset", "Reset now — all back to Active", Glyphs.Repeat, "violet",
                    () => TaskListEditor.ResetNow(record)));
            icons.Items.Add(WorkspaceUi.MenuIconAction("list-delete", "Delete list…", Glyphs.Delete, "red",
                () => TaskListEditor.Remove(record), separated: true));
            return icons;
        }
        var menu = new ContextMenu();
        void Add(string title, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = title, IsEnabled = enabled };
            item.Click += (_, e) => { e.Handled = true; action(); };
            menu.Items.Add(item);
        }
        // Share without opening the list (2.25). The list is read again when the line is chosen.
        bool any = TaskShareSource.ForList(id).Items.Count > 0;
        Add("Share…", () => TaskShareWindow.OpenFor(() => TaskShareSource.ForList(id), TaskShareScope.All), any);
        Add("Copy full list", () => TaskShareActions.QuickCopy(() => TaskShareSource.ForList(id), TaskShareScope.All), any);
        if (record == null || TaskLists.IsPending(record, AppState.Current.Settings.TaskLists)) return menu;
        menu.Items.Add(new Separator());
        // Round 3 (design A): the list's name is the way to edit it, so the menu has no Edit line.
        if (!WorkspaceUi.ButtonsLeft) Add("Edit list…", () => TaskListEditor.Edit(record));
        Add(record.Pinned ? "Unpin list" : "Pin list", () => TaskListEditor.TogglePin(record));
        Add("New list inside this list…", () => TaskListEditor.Create(record.Id));
        Add("Move this list into another list…", () => MoveListWindow.Open(record));
        if (TaskListCycle.IsRecursive(record)) Add("Reset now — all back to Active", () => TaskListEditor.ResetNow(record));
        menu.Items.Add(new Separator());
        Add("Delete list…", () => TaskListEditor.Remove(record));
        return menu;
    }

    private Button? TaskBadge(Item item, bool always = false)
    {
        // Inside a list every task is in that list, so the badge is left out — except in search results, which come from every list.
        if (item.Tab != Tab.TASKS || (CurrentLocation.IsInsideList && !always)) return null;
        // 2.43: the list the task lives in; without one that is Un-grouped. Inside Today's Pending every row has it.
        long id = TaskLists.HomeIdOf(item, AppState.Current.Settings.TaskLists) ?? TaskLists.UngroupedId;
        var record = TaskLists.Live(AppState.Current.Settings.TaskLists).FirstOrDefault(l => l.Id == id);
        var name = record?.Name ?? TaskLists.UngroupedName;
        // ↻ marks a task that lives in a Recursive list.
        var button = WorkspaceUi.Link($"task-list-badge-{item.Id}", "Open list " + name,
            (TaskListCycle.IsRecursive(record) ? "↻ " : "📋 ") + name, () => OpenTaskList(id), 11);
        button.Foreground = ListBrush(record) ?? Ui.Res("AccentBrush");
        // 2.44: a list inside another list says where it is.
        if (record != null && TaskTree.Of(AppState.Current.Settings.TaskLists).InsideText(record.Id) is { Length: > 0 } inside)
            button.ToolTip = $"Open {name} — inside {inside}";
        return button;
    }
}

public sealed class TaskListEditor : EditorWindow
{
    private readonly TaskList? _original;
    // 2.44: the list a new list is made inside (0 = the top level). An existing list is moved with Move list.
    private readonly long _parentId;
    private readonly TextBox _name = new();
    private readonly WrapPanel _icons = new();
    private string _icon;
    private readonly CheckBox _pinned = new() { Content = "Pinned" };
    // List type and cycle (2.32, approved designs of 9-12 Dec 2026).
    private static readonly string[] DayNames = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
    private static readonly int[] ResetTimes = { 0, 240, 300, 360 };
    private bool _recursive;
    private string? _color;
    private readonly StackPanel _cycleArea = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly ComboBox _cycle = new();
    private readonly WrapPanel _weekDays = new();
    private readonly CheckBox[] _dayBoxes = new CheckBox[7];
    private readonly TextBox _monthDays = new();
    private readonly TextBox _everyN = new() { Width = 60 };
    private readonly ComboBox _everyUnit = new() { Width = 120 };
    private readonly ComboBox _resetTime = new();
    private readonly List<int> _resetChoices = new();

    private static void Detach(FrameworkElement control) => (control.Parent as Panel)?.Children.Remove(control);

    private void ShowCycle()
    {
        foreach (var control in new FrameworkElement[] { _cycle, _weekDays, _monthDays, _everyN, _everyUnit, _resetTime }) Detach(control);
        _cycleArea.Children.Clear();
        if (!_recursive) { _cycleArea.Children.Add(Ui.Sub("Normal: a ticked task stays in Done.")); return; }
        _cycleArea.Children.Add(Ui.Sub("Recursive: every task returns to Active at each reset."));
        _cycleArea.Children.Add(Labeled("Repeats", _cycle));
        switch (TaskListCycle.Modes[Math.Max(0, _cycle.SelectedIndex)])
        {
            case "WEEKLY": _cycleArea.Children.Add(Labeled("On these days", _weekDays)); break;
            case "MONTHLY": _cycleArea.Children.Add(Labeled("Day(s) of the month, e.g. 1,15", _monthDays)); break;
            case "EVERY_N": _cycleArea.Children.Add(Labeled("Every", Ui.Row(_everyN, new Border { Width = 8 }, _everyUnit))); break;
        }
        _cycleArea.Children.Add(Labeled("Reset time", _resetTime));
    }

    private void BuildTypeAndColour(TaskList? list)
    {
        _recursive = TaskListCycle.IsRecursive(list);
        _color = TaskListCycle.CleanColor(list?.Color);
        string mode = list == null ? "DAILY" : TaskListCycle.Mode(list);
        var days = list?.CycleDays ?? new List<int>();
        foreach (var label in new[] { "Every day", "Every week on chosen days", "Every month on chosen day(s)", "Every N days, weeks or months" }) _cycle.Items.Add(label);
        _cycle.SelectedIndex = Math.Max(0, Array.IndexOf(TaskListCycle.Modes, mode));
        WorkspaceUi.Identify(_cycle, "task-list-cycle", "Repeats");
        for (int d = 1; d <= 7; d++)
        {
            _dayBoxes[d - 1] = WorkspaceUi.Identify(new CheckBox { Content = DayNames[d - 1], IsChecked = mode == "WEEKLY" && days.Contains(d), Margin = new Thickness(0, 0, 12, 4) },
                $"task-list-day-{d}", DayNames[d - 1]);
            _weekDays.Children.Add(_dayBoxes[d - 1]);
        }
        _monthDays.Text = mode == "MONTHLY" ? string.Join(",", days.Where(d => d is >= 1 and <= 31)) : "";
        _everyN.Text = (list == null ? 1 : TaskListCycle.EveryN(list)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var unit in new[] { "day(s)", "week(s)", "month(s)" }) _everyUnit.Items.Add(unit);
        _everyUnit.SelectedIndex = list == null ? 0 : TaskListCycle.Unit(list) switch { "W" => 1, "M" => 2, _ => 0 };
        int reset = list == null ? 0 : TaskListCycle.ResetMinuteOf(list);
        _resetChoices.AddRange(ResetTimes.Contains(reset) ? ResetTimes : ResetTimes.Append(reset).OrderBy(m => m).ToArray());
        foreach (var minute in _resetChoices) _resetTime.Items.Add(TaskListCycle.TimeLabel(minute) + (minute == 0 ? " (start of the day)" : ""));
        _resetTime.SelectedIndex = _resetChoices.IndexOf(reset);
        WorkspaceUi.Identify(_resetTime, "task-list-reset-time", "Reset time");

        string colourGroup = "taskListColour" + Guid.NewGuid().ToString("N");
        var colours = new WrapPanel();
        var plain = WorkspaceUi.Identify(Ui.Chip("Default", colourGroup, _color == null, () => _color = null), "task-list-colour-default", "Default colour");
        plain.Margin = new Thickness(0, 0, 6, 6);
        colours.Children.Add(plain);
        int index = 0;
        foreach (var hex in TaskListCycle.Colors.Concat(_color != null && !TaskListCycle.Colors.Contains(_color) ? new[] { _color } : Array.Empty<string>()))
        {
            var chip = WorkspaceUi.Identify(Ui.Chip("●  Aa", colourGroup, _color == hex, () => _color = hex), $"task-list-colour-{index++}", "Name colour " + hex);
            chip.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            chip.FontWeight = FontWeights.SemiBold; chip.Margin = new Thickness(0, 0, 6, 6);
            colours.Children.Add(chip);
        }
        Field("Name colour", colours);

        string typeGroup = "taskListType" + Guid.NewGuid().ToString("N");
        var normal = WorkspaceUi.Identify(Ui.Chip("Normal", typeGroup, !_recursive, () => { _recursive = false; ShowCycle(); }), "task-list-type-normal", "Normal list");
        var recursive = WorkspaceUi.Identify(Ui.Chip("↻ Recursive", typeGroup, _recursive, () => { _recursive = true; ShowCycle(); }), "task-list-type-recursive", "Recursive list");
        normal.Margin = new Thickness(0, 0, 6, 0);
        Field("List type", Ui.Row(normal, recursive));
        Form.Children.Add(_cycleArea);
        _cycle.SelectionChanged += (_, _) => ShowCycle();
        ShowCycle();
    }

    /// <summary>What the cycle boxes say, or an error to show. Days are empty for Every day and Every N.</summary>
    private bool ReadCycle(out string mode, out List<int> days, out int n, out string unit, out int resetMinute, out string? error)
    {
        mode = TaskListCycle.Modes[Math.Max(0, _cycle.SelectedIndex)];
        days = new List<int>(); n = 1; error = null;
        unit = _everyUnit.SelectedIndex switch { 1 => "W", 2 => "M", _ => "D" };
        resetMinute = _resetChoices[Math.Max(0, _resetTime.SelectedIndex)];
        if (mode == "WEEKLY")
        {
            for (int d = 1; d <= 7; d++) if (_dayBoxes[d - 1].IsChecked == true) days.Add(d);
            if (days.Count == 0) { error = "Choose at least one day of the week."; return false; }
        }
        if (mode == "MONTHLY")
        {
            foreach (var part in _monthDays.Text.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(part, out var day) || day < 1 || day > 31) { error = "Days of the month are numbers from 1 to 31, for example 1,15."; return false; }
                if (!days.Contains(day)) days.Add(day);
            }
            if (days.Count == 0) { error = "Enter at least one day of the month, for example 1."; return false; }
        }
        if (mode == "EVERY_N" && (!int.TryParse(_everyN.Text.Trim(), out n) || n < 1 || n > 99))
        { error = "\"Every\" is a number from 1 to 99."; return false; }
        return true;
    }

    private TaskListEditor(TaskList? list, long parentId = 0) : base(list == null ? "New task list" : "Edit task list", 460)
    {
        _original = list;
        _parentId = list == null ? parentId : 0;
        var tree = TaskTree.Of(AppState.Current.Settings.TaskLists);
        string inside = list == null ? (parentId > 0 ? tree.PathText(parentId) : "") : tree.InsideText(list.Id);
        if (inside.Length > 0)
        {
            var where = Ui.Sub((list == null ? "New list inside " : "Inside ") + inside + (list == null ? "" : " · use Move list to change this"));
            where.TextWrapping = TextWrapping.Wrap;
            where.Margin = new Thickness(0, 0, 0, 8);
            Form.Children.Add(WorkspaceUi.Identify(where, "task-list-inside", "Inside " + inside));
        }
        _name.Text = list?.Name ?? ""; _pinned.IsChecked = list?.Pinned == true;
        WorkspaceUi.Identify(_name, "task-list-name", "List name");
        // An icon picker replaces the free-text box (approved F14). Same emoji text as the phone stores.
        _icon = TaskListIcons.Selected(list?.Icon);
        string group = "taskListIcon" + Guid.NewGuid().ToString("N");
        int n = 0;
        foreach (var choice in TaskListIcons.Choices(list?.Icon))
        {
            var chip = WorkspaceUi.Identify(Ui.Chip(choice, group, choice == _icon, () => _icon = choice), $"task-list-icon-{n++}", "Icon " + choice);
            chip.FontSize = 18; chip.MinWidth = 44; chip.Margin = new Thickness(0, 0, 6, 6);
            _icons.Children.Add(chip);
        }
        WorkspaceUi.Identify(_icons, "task-list-icons", "List icon");
        Field("List name", _name); Field("Icon", _icons);
        BuildTypeAndColour(list);
        _pinned.Margin = new Thickness(0, 10, 0, 0);
        Form.Children.Add(_pinned);
        EnableUnsavedGuard();
        AddButtons(list == null ? "Create" : "Save");
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }
    public static void Create() => new TaskListEditor(null).Open();

    /// <summary>New list inside another list (2.44). The reason is shown when that list cannot hold one.</summary>
    public static void Create(long parentId)
    {
        var settings = AppState.Current.Settings;
        if (TaskTree.Of(settings.TaskLists).NewInsideProblem(parentId, settings.ListLevels) is { } problem) { Ui.Info(problem); return; }
        new TaskListEditor(null, parentId).Open();
    }
    public static void Edit(TaskList list) => new TaskListEditor(list).Open();
    private static long NextStamp(long old, long now) => Math.Max(now, old == long.MaxValue ? old : old + 1);

    protected override bool Save()
    {
        var state = AppState.Current;
        var name = _name.Text.Trim();
        if (!TaskLists.ValidName(name)) { ShowWarning("Enter a name. \"Un-grouped\", \"Ungrouped\" and \"Unsorted\" cannot be used: Un-grouped is the standing list for tasks without a list."); return false; }
        if (TaskLists.Live(state.Settings.TaskLists).Any(l => l.Id != _original?.Id && string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)))
        { ShowWarning("A task list already has that name."); return false; }
        var current = _original == null ? null : state.Settings.TaskLists.FirstOrDefault(l => l.Id == _original.Id);
        if (_original != null && (current == null || current.DeletedAt != null))
        { ShowWarning("This list was removed on another device. Close this window and choose another list."); return false; }
        if (_original != null && current!.UpdatedAt != _original.UpdatedAt)
        { ShowWarning("This list changed while you were editing. Reopen it before saving."); return false; }
        string mode = "DAILY", unit = "D"; var days = new List<int>(); int n = 1, resetMinute = 0;
        if (_recursive && !ReadCycle(out mode, out days, out n, out unit, out resetMinute, out var cycleError))
        { ShowWarning(cycleError); return false; }
        // In a Recursive list the list is the repeat: tasks that repeat on their own are asked about first.
        var repeating = current == null || !_recursive || TaskListCycle.IsRecursive(current) ? new List<Item>()
            : TaskLists.Members(state.Data.Items, current.Id, state.Settings.TaskLists).Where(i => i.RepeatMode != "OFF").ToList();
        if (repeating.Count > 0 && !Ui.Confirm($"{repeating.Count} task(s) in this list repeat on their own. In a Recursive list the list is the repeat, " +
                "so their own Repeat will be switched off. Continue?")) return false;
        if (current == null && _parentId > 0 && TaskTree.Of(state.Settings.TaskLists).NewInsideProblem(_parentId, state.Settings.ListLevels) is { } problem)
        { ShowWarning(problem); return false; }
        var list = TaskListCycle.WithType((current ?? new TaskList { Id = Ids.Next(), CreatedAt = state.Now, ParentId = _parentId > 0 ? _parentId : null }) with
        {
            Name = name, Icon = TaskListIcons.ToStored(_icon, current?.Icon), Color = _color,
            Pinned = _pinned.IsChecked == true, UpdatedAt = NextStamp(current?.UpdatedAt ?? 0, state.Now),
        }, _recursive, mode, days, n, unit, resetMinute, state.Now);
        if (current != null && (current.Name != name || repeating.Count > 0))
            state.UpsertMany(TaskLists.Members(state.Data.Items, current.Id, state.Settings.TaskLists)
                .Select(i => i with
                {
                    ListId = list.Id, Group = name,
                    RepeatMode = repeating.Count > 0 ? "OFF" : i.RepeatMode,
                    RepeatCount = repeating.Count > 0 ? null : i.RepeatCount,
                }).ToList());
        // The new list is shown at once: its parent's branch opens on the Tasks page.
        if (current == null && _parentId > 0) ItemsView.OpenBranch(_parentId);
        state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { list }) }));
        return true;
    }

    public static void TogglePin(TaskList list)
    {
        var state = AppState.Current;
        var current = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == list.Id);
        if (current == null) return;
        var changed = current with { Pinned = !current.Pinned, UpdatedAt = NextStamp(current.UpdatedAt, state.Now) };
        state.UpdateSettings(s => s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { changed }) });
    }

    /// <summary>Reset now: every Done task of a Recursive list goes back to Active, with Undo.</summary>
    public static void ResetNow(TaskList list)
    {
        var state = AppState.Current;
        var current = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == list.Id);
        if (current == null || !TaskListCycle.IsRecursive(current)) return;
        long now = state.Now;
        var before = TaskLists.Members(state.Data.Items, current.Id, state.Settings.TaskLists).Where(i => i.Done).ToList();
        var changed = TaskListCycle.ResetNow(before, now);
        if (changed.Count == 0) { App.Current.Main.Snack("Nothing to reset — every task is already Active."); return; }
        state.UpsertMany(changed);
        // Times already passed today do not ring again.
        state.MarkFired(changed.Where(i => i.DueAt is long due && due <= now).Select(i => Reminders.ItemKey(i.Id, i.DueAt!.Value)).ToList());
        var ids = changed.Select(i => i.Id).ToHashSet();
        var stamps = state.Data.Items.Where(i => ids.Contains(i.Id)).ToDictionary(i => i.Id, i => i.UpdatedAt);
        App.Current.Main.Snack($"{changed.Count} task(s) back to Active in {current.Name}", () =>
        {
            // Only tasks nobody touched since the reset go back to Done.
            var undo = before.Where(old => state.Item(old.Id) is { DeletedAt: null } latest &&
                stamps.TryGetValue(old.Id, out var at) && latest.UpdatedAt == at).ToList();
            if (undo.Count > 0) state.UpsertMany(undo);
            if (undo.Count < before.Count) App.Current.Main.Snack("Some tasks changed again; Undo was applied to the rest.");
        });
    }

    /// <summary>Delete list… (round 3, step 5): the list and its tasks go to the Bin together for 30 days.</summary>
    public static void Remove(TaskList list)
    {
        var state = AppState.Current;
        var current = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == list.Id);
        if (current == null) return;
        if (TaskLists.IsPending(current, state.Settings.TaskLists))
        { Ui.Info(TaskLists.PendingName + " is the default list. It shows references to tasks in your lists and cannot be deleted."); return; }
        // 2.44: the lists inside it and all their tasks go to the Bin with it; Restore brings all of it back.
        var inside = TaskTree.Of(state.Settings.TaskLists).Descendants(current.Id);
        int count = inside.Prepend(current).Sum(l => TaskLists.Members(state.Data.Items, l.Id, state.Settings.TaskLists).Count);
        if (!Ui.Confirm(TaskBin.DeleteQuestion(current.Name, inside.Count, count))) return;
        if (state.DeleteTaskList(current.Id) is not { } gone) return;
        App.Current.Main.Snack(TaskBin.DeletedMessage(current.Name, gone.Inside, gone.Tasks.Count), () =>
        {
            var latest = state.BinLists.FirstOrDefault(l => l.Id == current.Id);
            if (latest == null || latest.UpdatedAt != gone.List.UpdatedAt)
            { App.Current.Main.Snack("The list changed again; Undo was not applied."); return; }
            state.RestoreBin(new[] { latest }, Array.Empty<Item>(), Array.Empty<CallReminder>());
        });
    }
}
