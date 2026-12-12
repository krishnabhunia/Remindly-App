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
    private readonly TaskNavigationState _navigation = new();
    private readonly StackPanel _breadcrumbs = Ui.Row();
    private readonly StackPanel _rootTabs = Ui.Row();
    private readonly StackPanel _statusTabs = Ui.Row();
    private readonly WorkspaceSearchBox _search = new();
    private readonly TextBox _quick = new();
    private readonly ComboBox _destination = new() { DisplayMemberPath = "Label", MinWidth = 150, MaxWidth = 220 };
    private readonly TextBlock _addTo = Ui.Sub("");
    private readonly ComboBox _sort = new() { Width = 110 };
    private readonly Border _composer = new();
    private readonly Dictionary<long, Button> _listButtons = new();
    private Button _primaryButton = null!, _listMoreButton = null!, _addButton = null!, _shareButton = null!;
    private RadioButton _listsTab = null!, _allTab = null!, _activeTab = null!, _doneTab = null!;
    private bool _ready, _restoring;
    private long _renderGeneration;
    private long? _focusListOnReturn;
    private TaskPageMemory? _restoreView;
    private string _destinationSignature = "";
    private sealed record DestinationChoice(long? Id, string Label);

    public TaskLocation CurrentLocation => _tab == Tab.TASKS ? _navigation.Current : TaskLocation.AllTasks;
    private bool HasCommandFilter => _tab == Tab.TASKS && CurrentLocation.QuickView != AllView;
    private long? TaskListForNew => _tab == Tab.TASKS && CurrentLocation.IsInsideList ? CurrentLocation.ListId : null;
    private TaskList? CurrentList => TaskLists.Live(AppState.Current.Settings.TaskLists)
        .FirstOrDefault(l => l.Id == CurrentLocation.ListId);

    /// <summary>Today's Pending, created the first time a task needs it.</summary>
    public static long PendingListId()
    {
        var state = AppState.Current;
        if (TaskLists.Pending(state.Settings.TaskLists) is { } list) return list.Id;
        state.UpdateSettings(s => TaskLists.EnsurePending(s, state.Now));
        return TaskLists.Pending(state.Settings.TaskLists)?.Id ?? TaskLists.PendingId;
    }

    /// <summary>"Added Tue, 08 Dec, 19:05" — the day the task was created; editing never changes it.</summary>
    internal static string AddedText(Item item, long now) => item.CreatedAt <= 0 ? "" : "Added " +
        (Clock.ToLocal(item.CreatedAt).Year == Clock.ToLocal(now).Year ? Clock.FormatDay(item.CreatedAt) : Clock.FormatDate(item.CreatedAt)) +
        ", " + Clock.FormatTime(item.CreatedAt);

    private Button _overviewTaskButton = null!;
    // Inside a Recursive list: the cycle, the progress of this cycle, the next reset and Reset now (2.32).
    private readonly TextBlock _recursiveText = Ui.Text("", 13);
    private readonly Border _recursiveBanner = new() { Visibility = Visibility.Collapsed };

    /// <summary>The colour chosen for a list's name, or null for the theme's ink.</summary>
    internal static Brush? ListBrush(TaskList? list)
    {
        if (TaskListCycle.CleanColor(list?.Color) is not string hex) return null;
        try { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); brush.Freeze(); return brush; }
        catch (FormatException) { return null; }
    }

    internal static string RecursiveSummary(TaskList list, int done, int total, long now)
    {
        var next = TaskListCycle.NextBoundary(list, now);
        return $"↻ Recursive · {TaskListCycle.Label(list)} · resets at {TaskListCycle.TimeLabel(TaskListCycle.ResetMinuteOf(list))} · " +
            $"{done} of {total} done" + (next is long at ? " · Next reset: " + Clock.FormatDayTime(at) : "");
    }

    // Round 3, step 3: design A lines every action up on the left, under the title.
    private readonly bool _left = WorkspaceLayout.ButtonsLeft(Theme.Design);
    private readonly TextBlock _titlePencil = Ui.Glyph(Glyphs.Edit, 13, Ui.Res("InkSubtleBrush"));
    private Button _titleButton = null!;
    private readonly Border _strip = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _stripText = Ui.Text("", 13.5);
    private Button _stripUndo = null!;
    private Action? _stripAction;

    private void BuildWorkspaceChrome()
    {
        _breadcrumbs.Margin = new Thickness(0, 0, 0, 12);
        SetDock(_breadcrumbs, Dock.Top);
        Children.Add(_breadcrumbs);
        _primaryButton = WorkspaceUi.Identify(Ui.Primary("+ New task", CreateInScope), "workspace-new", "New task");
        // Inside a list: a ⋯ menu with Share, Pin / Unpin, Reset now and Delete. The name itself opens Edit list.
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
                menu.PlacementTarget = _shareButton;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
            }
            catch (Exception ex)
            {
                Log.Error("Share: the Share menu could not be opened", ex);
                App.Current.Main.Snack("The Share menu could not be opened. Nothing was changed.");
            }
        };
        // New task beside New list on the overview; with no list chosen it goes to Today's Pending.
        _overviewTaskButton = WorkspaceUi.Identify(Ui.Btn("+ New task", () => ItemEditor.New(Tab.TASKS),
            "New task — goes to Today's Pending unless you choose another list"), "workspace-new-task", "New task");
        _overviewTaskButton.Margin = new Thickness(0, 0, 8, 0);

        // Click the list's name to edit it (approved 10 Dec 2026): the title is a button inside a list.
        _title.TextWrapping = TextWrapping.NoWrap;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _titlePencil.Margin = new Thickness(8, 4, 0, 0);
        _titlePencil.VerticalAlignment = VerticalAlignment.Center;
        _titleButton = WorkspaceUi.Action("edit-current-list", "Edit this list", Ui.Row(_title, _titlePencil),
            () => { if (CurrentList is { } list && WorkspaceLayout.NameOpensEditor(list, AppState.Current.Settings.TaskLists)) TaskListEditor.Edit(list); });
        _titleButton.Padding = new Thickness(0);
        _titleButton.HorizontalAlignment = HorizontalAlignment.Left;
        _titleButton.HorizontalContentAlignment = HorizontalAlignment.Left;
        var titleRow = Ui.Row(_titleButton);
        var heading = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, _left ? 10 : 14) };
        FrameworkElement? rightActions = null;
        if (_left)
        {
            // ⋯ sits right beside the name.
            _listMoreButton.Margin = new Thickness(6, 0, 0, 0);
            titleRow.Children.Add(_listMoreButton);
        }
        else
        {
            rightActions = Ui.Row(_shareButton, _listMoreButton, _overviewTaskButton, _primaryButton);
            SetDock(rightActions, Dock.Right);
            heading.Children.Add(rightActions);
        }
        heading.Children.Add(Ui.Stack(titleRow, _count));
        // The title sits in a row with its pencil (and ⋯), so a long name is trimmed to the room that is left.
        void FitTitle() => _title.MaxWidth = Math.Max(140, heading.ActualWidth - (rightActions?.ActualWidth ?? 0) - 90);
        heading.SizeChanged += (_, _) => FitTitle();
        if (rightActions != null) rightActions.SizeChanged += (_, _) => FitTitle();
        SetDock(heading, Dock.Top);
        Children.Add(heading);

        var resetNow = WorkspaceUi.Identify(Ui.Btn("↻ Reset now", () => { if (CurrentList is { } list) TaskListEditor.ResetNow(list); },
            "Every task of this list goes back to Active now"), "recursive-reset-now", "Reset now");
        resetNow.Margin = new Thickness(0, 0, 12, 0);
        _recursiveText.VerticalAlignment = VerticalAlignment.Center;
        _recursiveBanner.Child = Ui.Row(resetNow, WorkspaceUi.Identify(_recursiveText, "recursive-summary", "Recursive list"));
        _recursiveBanner.Padding = new Thickness(10, 8, 10, 8);
        _recursiveBanner.Margin = new Thickness(0, 0, 0, 12);
        _recursiveBanner.CornerRadius = new CornerRadius(8);
        _recursiveBanner.BorderThickness = new Thickness(1);
        _recursiveBanner.BorderBrush = Ui.Res("BorderBrush");
        _recursiveBanner.Background = Ui.Res("AccentSoftBrush");
        SetDock(_recursiveBanner, Dock.Top);
        if (!_left) Children.Add(_recursiveBanner);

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
        var toolbar = WorkspaceUi.Identify(new WrapPanel { Margin = new Thickness(0, 0, 0, 10) }, "workspace-actions", "Actions");
        // Design A: one bar, left to right — New task, New list, Lists / All tasks, Active / Done, search, sort, Share.
        var bar = _left
            ? new FrameworkElement[] { _overviewTaskButton, _primaryButton, _rootTabs, _statusTabs, _search, clear, _sort, _shareButton }
            : new FrameworkElement[] { _rootTabs, _statusTabs, _search, clear, _sort };
        foreach (var child in bar)
        { child.Margin = new Thickness(0, 0, 10, 5); child.VerticalAlignment = VerticalAlignment.Center; toolbar.Children.Add(child); }
        if (_left) _overviewTaskButton.Style = (Style)Application.Current.Resources["Primary"];
        SetDock(toolbar, Dock.Top); Children.Add(toolbar);

        // Design A: messages (added, deleted, reset, restored) and their Undo sit in a strip right under the buttons.
        _stripText.VerticalAlignment = VerticalAlignment.Center;
        _stripText.MaxWidth = 640;
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_stripText, System.Windows.Automation.AutomationLiveSetting.Polite);
        WorkspaceUi.Identify(_stripText, "message-text", "Message");
        _stripUndo = WorkspaceUi.Identify(Ui.Btn("Undo", () => { var undo = _stripAction; undo?.Invoke(); }, "Undo this change"), "message-undo", "Undo");
        _stripUndo.Margin = new Thickness(12, 0, 0, 0);
        _stripUndo.Padding = new Thickness(10, 3, 10, 3);
        var tick = Ui.Glyph(Glyphs.Check, 13, Ui.Res("AccentInkBrush"));
        tick.Margin = new Thickness(0, 0, 8, 0);
        tick.VerticalAlignment = VerticalAlignment.Center;
        _strip.Child = Ui.Row(tick, _stripText, _stripUndo);
        _strip.Padding = new Thickness(12, 6, 8, 6);
        _strip.Margin = new Thickness(0, 0, 0, 10);
        _strip.CornerRadius = new CornerRadius(8);
        _strip.HorizontalAlignment = HorizontalAlignment.Left;
        _strip.Background = Ui.Res("AccentSoftBrush");
        WorkspaceUi.Identify(_strip, "message-strip", "Message");
        SetDock(_strip, Dock.Top);
        if (_left) Children.Add(_strip);

        WorkspaceUi.Identify(_quick, "quick-task-title", "New task title");
        _quick.MinWidth = 80;
        _quick.TextChanged += (_, _) => ValidateQuickAdd();
        _quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { QuickAdd(); e.Handled = true; } };
        WorkspaceUi.Identify(_destination, "quick-task-list", "Choose destination list");
        _destination.SelectionChanged += (_, _) => ValidateQuickAdd();
        _addButton = WorkspaceUi.Identify(Ui.Btn("Add task", QuickAdd), "quick-task-add", "Add task");
        var destinationArea = Ui.Stack(_destination, _addTo);
        destinationArea.Margin = new Thickness(10, 0, 10, 0);
        if (_left)
        {
            // The Add button comes right after a shorter box, not at the far end of a full-width one.
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1000, GridUnitType.Star), MaxWidth = 440 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _addButton.Margin = new Thickness(8, 0, 0, 0);
            destinationArea.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_quick, 0); Grid.SetColumn(_addButton, 1); Grid.SetColumn(destinationArea, 2);
            row.Children.Add(_quick); row.Children.Add(_addButton); row.Children.Add(destinationArea);
            _composer.Child = row;
        }
        else _composer.Child = Ui.Columns("*,Auto,Auto", _quick, destinationArea, _addButton);
        _composer.Padding = new Thickness(10);
        _composer.BorderThickness = new Thickness(1);
        _composer.BorderBrush = Ui.Res("BorderBrush");
        _composer.Background = Ui.Res("CardBrush");
        _composer.CornerRadius = new CornerRadius(8);
        _composer.Margin = new Thickness(0, 0, 0, 12);
        SetDock(_composer, Dock.Top); Children.Add(_composer);
        if (_left) Children.Add(_recursiveBanner);
    }

    /// <summary>Design A: the window's messages show here, under the buttons, instead of at the bottom of the window.</summary>
    public bool ShowMessage(string message, Action? undo)
    {
        if (!_left) return false;
        _stripText.Text = message;
        _stripAction = undo;
        _stripUndo.Visibility = undo == null ? Visibility.Collapsed : Visibility.Visible;
        _strip.Visibility = Visibility.Visible;
        return true;
    }

    public void HideMessage()
    {
        _stripAction = null;
        _strip.Visibility = Visibility.Collapsed;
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
        RestoreMemory(_navigation.Go(target, ReadMemory()));
        CommandView = target.QuickView;
        Refresh();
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
    }

    // Called before an ordinary refresh, including when Command Dark changes its sidebar filter.
    private void ReconcileNavigation()
    {
        if (_tab != Tab.TASKS) return;
        if (_design == Designs.Command && CurrentLocation.QuickView != CommandView)
            RestoreMemory(_navigation.Go(CommandView == AllView ? TaskLocation.Lists : new TaskLocation(-1, CommandView), ReadMemory()));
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
            // Design A: New task is always the main button; on the overview New list sits beside it as an ordinary button.
            if (_left)
            {
                if (tasks && location.IsOverview) _primaryButton.ClearValue(StyleProperty);
                else _primaryButton.Style = (Style)Application.Current.Resources["Primary"];
            }
            // The list's name opens Edit list. Today's Pending keeps its name and cannot be deleted, so it has
            // no name to edit and no ⋯ menu; neither has Unsorted.
            bool editable = tasks && location.IsInsideList && WorkspaceLayout.NameOpensEditor(CurrentList, AppState.Current.Settings.TaskLists);
            _titleButton.IsHitTestVisible = editable;
            _titleButton.Focusable = editable;
            _titleButton.ToolTip = editable ? CurrentList!.Name + " — click the name to edit this list" : null;
            _titlePencil.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            _listMoreButton.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            bool recursive = tasks && location.IsInsideList && TaskListCycle.IsRecursive(CurrentList);
            _recursiveBanner.Visibility = recursive ? Visibility.Visible : Visibility.Collapsed;
            if (recursive) _recursiveText.Text = RecursiveSummary(CurrentList!, scoped.Count(i => i.Done), scoped.Count, AppState.Current.Now);
            _shareButton.Visibility = location.ShowTaskControls ? Visibility.Visible : Visibility.Collapsed;
            _sort.Visibility = tasks && location.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            _composer.Visibility = location.ShowTaskControls || (tasks && location.IsOverview) ? Visibility.Visible : Visibility.Collapsed;
            _search.Hint = tasks ? TaskWorkspaceRules.SearchHint(location, TaskScopeTitle("Tasks")) : "Search learning items";
            _quick.ToolTip = tasks && location.IsInsideList ? "Add a task to " + TaskScopeTitle("this list")
                : tasks ? "Add a task — with no list chosen it goes to " + TaskLists.PendingName : "Add a learning item";
            _destination.Visibility = tasks && !location.IsInsideList && !location.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            _addTo.Visibility = _destination.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _addTo.Text = !tasks ? "Adds to Learn" : location.IsInsideList ? "Adds to " + TaskScopeTitle("Unsorted") : "Adds to " + TaskLists.PendingName;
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
        var lists = TaskLists.Live(AppState.Current.Settings.TaskLists).OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var signature = System.Text.Json.JsonSerializer.Serialize(lists.Select(l => new { l.Id, l.Name }));
        if (_destinationSignature == signature && _destination.Items.Count > 0) return;
        var selected = (_destination.SelectedItem as DestinationChoice)?.Id;
        _destinationSignature = signature;
        _destination.Items.Clear();
        // No list chosen means Today's Pending (id null here; the list is created on first use).
        _destination.Items.Add(new DestinationChoice(null, TaskLists.PendingName));
        _destination.Items.Add(new DestinationChoice(0, "Unsorted"));
        foreach (var list in lists.Where(l => !TaskLists.IsPending(l, lists))) _destination.Items.Add(new DestinationChoice(list.Id, list.Name));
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
        if (modifiers == ModifierKeys.Control && key == Key.F) { _search.Focus(); _search.SelectAll(); return true; }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C && CurrentLocation.ShowTaskControls)
        { TaskShareActions.QuickCopy(ShareSource, TaskShareScope.All); return true; }
        if (_tab != Tab.TASKS) return false;
        if (modifiers == ModifierKeys.Control && key == Key.N) { CreateInScope(); return true; }
        if (modifiers == ModifierKeys.Alt && key == Key.Left && !CurrentLocation.IsOverview) { BackInTasks(); return true; }
        // Esc also goes back, except while typing or choosing in a box (those keep their own Esc).
        if (modifiers == ModifierKeys.None && key == Key.Escape && !CurrentLocation.IsOverview &&
            focused is not (TextBoxBase or ComboBox or ComboBoxItem or PasswordBox))
        { BackInTasks(); return true; }
        return false;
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

    /// <summary>The Share ▾ menu. Lines with nothing to copy are greyed.</summary>
    internal ContextMenu ShareMenu()
    {
        var source = ShareSource();
        var menu = new ContextMenu();
        void Add(string id, string title, string? right, bool enabled, Action action)
        {
            var entry = WorkspaceUi.Identify(new MenuItem { Header = title, InputGestureText = right ?? "", IsEnabled = enabled }, id, title);
            entry.Click += (_, e) => { e.Handled = true; action(); };
            menu.Items.Add(entry);
        }
        int total = source.Items.Count, active = source.Count(done: false), done = source.Count(done: true);
        Add("share-copy-all", "Copy full list", "Ctrl+Shift+C", total > 0, () => TaskShareActions.QuickCopy(source, TaskShareScope.All));
        Add("share-copy-active", "Copy Active only", active.ToString(), active > 0, () => TaskShareActions.QuickCopy(source, TaskShareScope.Active));
        Add("share-copy-done", "Copy Done only", done.ToString(), done > 0, () => TaskShareActions.QuickCopy(source, TaskShareScope.Done));
        Add("share-copy-names", "Copy item names only", null, total > 0, () => TaskShareActions.QuickCopy(source, TaskShareScope.All, namesOnly: true));
        menu.Items.Add(new Separator());
        Add("share-choose", "Choose items…", null, total > 0, () => TaskShareWindow.OpenFor(source, TaskShareScope.Custom));
        Add("share-open", "Share…", "WhatsApp, e-mail", total > 0, () => TaskShareWindow.OpenFor(source, TaskShareScope.All));
        return menu;
    }

    private IEnumerable<Item> ScopeToTaskList(IEnumerable<Item> items) => _tab == Tab.TASKS && CurrentLocation.IsInsideList
        ? TaskLists.Members(items, CurrentLocation.ListId!.Value, AppState.Current.Settings.TaskLists) : items;

    private string TaskScopeTitle(string fallback)
    {
        if (_tab != Tab.TASKS || HasCommandFilter || CurrentLocation.IsOverview) return fallback;
        return CurrentLocation.IsAllTasks ? "All tasks" : CurrentLocation.ListId == 0 ? "Unsorted" : CurrentList?.Name ?? fallback;
    }

    private void ReplaceBody(UIElement content)
    {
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
        _title.Text = "Tasks";
        _count.Text = $"{lists.Count} lists · {state.LiveItems(Tab.TASKS).Count(i => !i.Done)} active tasks";
        var cards = new StackPanel(); _listButtons.Clear();
        var pending = TaskLists.Pending(lists);
        void AddCard(long id, string name, string? icon, TaskList? record)
        {
            if (query.Length > 0 && !name.Contains(query, StringComparison.OrdinalIgnoreCase)) return;
            var members = TaskLists.Members(state.Data.Items, id, state.Settings.TaskLists);
            int active = members.Count(i => !i.Done), done = members.Count(i => i.Done);
            var nameRow = new WrapPanel();
            var nameText = Ui.Text(TaskListIcons.Selected(icon) + "  " + name, 16, FontWeights.SemiBold, ListBrush(record));
            // Unsorted has no list record, so its menu holds the two share lines only.
            var more = WorkspaceUi.More($"task-list-menu-{id}", "More options for " + name, () => ListMenu(record, id));
            if (WorkspaceLayout.NameOpensEditor(record, lists))
            {
                // Click the name to edit the list; anywhere else on the card opens it (approved 10 Dec 2026).
                var pencil = Ui.Glyph(Glyphs.Edit, 12, Ui.Res("InkSubtleBrush"));
                pencil.Margin = new Thickness(7, 2, 0, 0);
                pencil.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(pencil, Dock.Right);
                var label = new DockPanel { LastChildFill = true };
                label.Children.Add(pencil); label.Children.Add(nameText);
                var edit = WorkspaceUi.Action($"edit-task-list-{id}", "Edit list " + name, label, () =>
                {
                    var latest = TaskLists.Live(AppState.Current.Settings.TaskLists).FirstOrDefault(l => l.Id == id);
                    if (latest != null) TaskListEditor.Edit(latest);
                });
                edit.ToolTip = "Click the name to edit this list";
                edit.Padding = new Thickness(2, 1, 4, 1);
                edit.MouseEnter += (_, _) => nameText.TextDecorations = TextDecorations.Underline;
                edit.MouseLeave += (_, _) => nameText.TextDecorations = null;
                nameRow.Children.Add(edit);
            }
            else nameRow.Children.Add(nameText);
            if (_left)
            {
                // Design A: the ⋯ menu sits beside the name, not at the far edge of the card.
                more.Margin = new Thickness(2, 0, 4, 0);
                more.VerticalAlignment = VerticalAlignment.Center;
                nameRow.Children.Add(more);
            }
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
                var tag = Ui.Sub("Default list · tasks added without a list land here");
                tag.Margin = new Thickness(10, 2, 0, 0);
                nameRow.Children.Add(WorkspaceUi.Identify(tag, "task-list-default-tag", "Default list"));
            }
            var summary = Ui.Stack(nameRow, Ui.Sub(members.Count == 0 ? "No tasks yet" : $"{active} active · {done} done"));
            var progress = Ui.Stack(Ui.Sub(members.Count == 0 ? "Empty list" : $"{done} of {members.Count} done"));
            progress.Width = 150;
            if (members.Count > 0) progress.Children.Add(new ProgressBar
            {
                Minimum = 0, Maximum = members.Count, Value = done, Height = 4,
                Margin = new Thickness(0, 6, 0, 0), Foreground = Ui.Res("AccentBrush"), Background = Ui.Res("NavSelectedBrush"),
            });
            progress.Margin = new Thickness(12, 0, 16, 0);
            var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name,
                Ui.Columns("*,Auto,Auto", summary, progress, Ui.Sub($"{active} active   ›")), () => OpenTaskList(id));
            open.Padding = new Thickness(12, 9, 12, 9);
            open.MinHeight = 64;
            _listButtons[id] = open;
            var card = _left ? Ui.Card(open) : Ui.Card(Ui.Columns("*,Auto", open, more));
            card.Padding = new Thickness(0); card.Margin = new Thickness(0, 0, 0, 7);
            card.SizeChanged += (_, _) => progress.Visibility = card.ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
            cards.Children.Add(card);
        }
        IEnumerable<TaskList> sorted = _sort.SelectedIndex == 1
            ? lists.OrderByDescending(l => l.Pinned).ThenByDescending(l => Math.Max(l.UpdatedAt,
                TaskLists.Members(state.Data.Items, l.Id, lists).Select(i => Math.Max(i.UpdatedAt, i.CreatedAt)).DefaultIfEmpty().Max()))
            : lists.OrderByDescending(l => l.Pinned).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase);
        // Today's Pending is always the first card (LINQ ordering is stable, so the chosen sort holds for the rest).
        if (pending != null) sorted = sorted.OrderByDescending(l => l.Id == pending.Id);
        // Pinned lists get their own heading above "All lists" (approved F7); both sorts keep pinned first.
        bool Shown(string name) => query.Length == 0 || name.Contains(query, StringComparison.OrdinalIgnoreCase);
        var visible = sorted.Where(l => Shown(l.Name)).ToList();
        bool unsorted = TaskLists.Members(state.Data.Items, 0, lists).Count > 0 && Shown("Unsorted");
        bool sections = visible.Any(l => l.Pinned), othersHeading = false;
        void Heading(string id, string text, bool pinned)
        {
            var label = Ui.Header(text);
            var row = pinned ? Ui.Row(Ui.Glyph(Glyphs.Pin, 12, Ui.Res("InkSubtleBrush")), new Border { Width = 6 }, label) : Ui.Row(label);
            row.Margin = new Thickness(2, cards.Children.Count == 0 ? 0 : 10, 0, 6);
            cards.Children.Add(WorkspaceUi.Identify(row, id, text));
        }
        if (sections) Heading("lists-pinned-heading", "Pinned", true);
        foreach (var list in visible)
        {
            if (sections && !list.Pinned && !othersHeading) { Heading("lists-all-heading", "All lists", false); othersHeading = true; }
            AddCard(list.Id, list.Name, list.Icon, list);
        }
        if (unsorted)
        {
            if (sections && !othersHeading) Heading("lists-all-heading", "All lists", false);
            AddCard(0, "Unsorted", null, null);
        }
        if (cards.Children.Count == 0)
            cards.Children.Add(Ui.EmptyState(query.Length > 0 ? "No matching lists" : "No task lists yet",
                query.Length > 0 ? "Clear the search to see all lists." : "Choose + New list to get started."));
        ReplaceBody(Ui.Scroll(cards));
        return true;
    }

    internal static ContextMenu ListMenu(TaskList? record, long id)
    {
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
        // No "Edit list…" line: the list's name opens Edit list (approved 10 Dec 2026).
        Add(record.Pinned ? "Unpin list" : "Pin list", () => TaskListEditor.TogglePin(record));
        if (TaskListCycle.IsRecursive(record)) Add("Reset now — all back to Active", () => TaskListEditor.ResetNow(record));
        menu.Items.Add(new Separator());
        Add("Delete list…", () => TaskListEditor.Remove(record));
        return menu;
    }

    private Button? TaskBadge(Item item)
    {
        if (item.Tab != Tab.TASKS || CurrentLocation.IsInsideList) return null;
        long id = TaskLists.ListIdOf(item, AppState.Current.Settings.TaskLists) ?? 0;
        var record = TaskLists.Live(AppState.Current.Settings.TaskLists).FirstOrDefault(l => l.Id == id);
        var name = record?.Name ?? "Unsorted";
        // ↻ marks a task that lives in a Recursive list.
        var button = WorkspaceUi.Link($"task-list-badge-{item.Id}", "Open list " + name,
            (TaskListCycle.IsRecursive(record) ? "↻ " : "📋 ") + name, () => OpenTaskList(id), 11);
        button.Foreground = ListBrush(record) ?? Ui.Res("AccentBrush");
        return button;
    }
}

public sealed class TaskListEditor : EditorWindow
{
    private readonly TaskList? _original;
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

    private TaskListEditor(TaskList? list) : base(list == null ? "New task list" : "Edit task list", 460)
    {
        _original = list;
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
    public static void Edit(TaskList list) => new TaskListEditor(list).Open();
    private static long NextStamp(long old, long now) => Math.Max(now, old == long.MaxValue ? old : old + 1);

    protected override bool Save()
    {
        var state = AppState.Current;
        var name = _name.Text.Trim();
        if (!TaskLists.ValidName(name)) { ShowWarning("Enter a name other than Unsorted."); return false; }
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
        var list = TaskListCycle.WithType((current ?? new TaskList { Id = Ids.Next(), CreatedAt = state.Now }) with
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

    public static void Remove(TaskList list)
    {
        var state = AppState.Current;
        var current = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == list.Id);
        if (current == null) return;
        if (TaskLists.IsPending(current, state.Settings.TaskLists))
        { Ui.Info(TaskLists.PendingName + " is the default list for tasks added without a list. It cannot be deleted."); return; }
        if (!Ui.Confirm($"Delete list \"{current.Name}\"? Its tasks will be kept in Unsorted. This also syncs to Android.")) return;
        var tasks = TaskLists.Members(state.Data.Items, current.Id, state.Settings.TaskLists);
        state.UpsertMany(tasks.Select(i => i with { ListId = null, Group = null }).ToList());
        var moved = state.Data.Items.Where(i => tasks.Any(t => t.Id == i.Id)).ToDictionary(i => i.Id, i => i.UpdatedAt);
        long stamp = NextStamp(current.UpdatedAt, state.Now);
        var deleted = current with { DeletedAt = stamp, UpdatedAt = stamp };
        state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { deleted }) }));
        App.Current.Main.Snack("List removed; tasks kept in Unsorted", () =>
        {
            var latest = state.Settings.TaskLists.FirstOrDefault(l => l.Id == current.Id);
            if (latest?.DeletedAt == null || latest.UpdatedAt != stamp)
            { App.Current.Main.Snack("The list changed again; Undo was not applied."); return; }
            var restored = current with { UpdatedAt = NextStamp(latest.UpdatedAt, state.Now), DeletedAt = null };
            state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { restored }) }));
            state.UpsertMany(state.Data.Items.Where(i => moved.TryGetValue(i.Id, out var editedAt) && i.UpdatedAt == editedAt &&
                    i.ListId == null && i.Group == null && i.DeletedAt == null)
                .Select(i => i with { ListId = current.Id, Group = current.Name }).ToList());
        });
    }
}
