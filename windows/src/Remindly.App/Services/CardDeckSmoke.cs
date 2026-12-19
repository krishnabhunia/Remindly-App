using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// 2.46 (round 9, approved 20 Dec 2026): the four layouts for list cards and task cards, chosen in Settings →
/// Appearance → List and task cards. Runs in the Windows smoke-test process after <see cref="TaskWorkspaceSmoke"/>,
/// whose checks were written for the cards of 2.45 and run on the Classic choice.
/// </summary>
internal static class CardDeckSmoke
{
    public static async Task Run(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        var state = AppState.Current;
        var snapshot = state.TakeSnapshot();
        string designBefore = state.Settings.Design;
        long now = state.Now;
        const long Day = 86_400_000L;

        var list = new TaskList { Id = Ids.Next(), Name = "R9 Cards", CreatedAt = now, UpdatedAt = now };
        var inner = new TaskList { Id = Ids.Next(), Name = "R9 Inside", CreatedAt = now, UpdatedAt = now, ParentId = list.Id };
        var weekly = TaskListCycle.WithType(new TaskList { Id = Ids.Next(), Name = "R9 Weekly", CreatedAt = now, UpdatedAt = now },
            true, "DAILY", null, 1, "D", 0, now);
        state.UpdateSettings(s => TaskLists.EnsurePending(TaskLists.Mirror(s with
        {
            ActionIcons = ActionIconModes.Always, ButtonsSide = ButtonSides.Left, TextScale = TextStyleRules.DefaultScale,
            TextStyles = new(), ColouredText = true, ShowAddedDay = true,
            TaskLists = TaskLists.Merge(s.TaskLists, new[] { list, inner, weekly }),
            Phone = s.Phone with { TasksMoveDelaySec = 3 },
        }), now));
        Item In(TaskList home, string title) => state.NewItem(Tab.TASKS, title) with { ListId = home.Id, Group = home.Name };
        // The two dated tasks are muted, so no reminder card opens over the page while it is checked.
        var overdue = In(list, "R9 Overdue task") with { DueAt = now - 2 * Day, DueHasTime = false, Notes = "R9 note", AlertType = "OFF" };
        var later = In(list, "R9 Later task") with { DueAt = now + 3 * Day, DueHasTime = false, AlertType = "OFF" };
        var plain = In(list, "R9 Plain task") with { DueAt = null };
        var done = In(list, "R9 Done task") with { Done = true, DoneAt = now, DueAt = null };
        var deep = In(inner, "R9 Inner task") with { DueAt = null };
        state.UpsertMany(new[] { overdue, later, plain, done, deep });
        // One task is also shown in Today's Pending: the same task in two places (2.43).
        state.Upsert(TaskLists.AddToPending(state.Item(later.Id)!, state.Settings.TaskLists, now));
        long pendingId = TaskLists.Pending(state.Settings.TaskLists)!.Id;
        ItemsView.ResetSortAndFilter();
        ItemsView.OpenBranch(list.Id);

        ItemsView view = null!;
        async Task Use(string layout)
        {
            state.UpdateSettingsQuiet(s => s with { CardLayout = layout });
            main.Restyle();
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            await Idle();
            view = (ItemsView)main.Page.Content;
            // A page continues from its place, search words included: every layout starts from the plain Tasks page.
            if (Find<TextBox>(view, "workspace-search") is { Text.Length: > 0 } box) { box.Text = ""; await Idle(); }
        }
        Point At(FrameworkElement element) => element.TranslatePoint(new Point(0, 0), view);
        bool Coloured(TextBlock? text, string brush) => text?.Foreground is SolidColorBrush ink && ink.Color == ((SolidColorBrush)Ui.Res(brush)).Color;
        string ListCardId(long id) => $"task-list-card-{id}";

        try
        {
            main.ChooseDesign(Designs.Fluent);
            await Idle();

            // ── Settings → Appearance → List and task cards ──
            string p = "R9 Settings: ";
            state.UpdateSettingsQuiet(s => s with { CardLayout = CardLayouts.Default });
            main.Restyle();
            await Idle();
            await OpenSettings(main, SettingsTabs.Appearance);
            var chips = CardLayouts.All.Select(l => Find<RadioButton>(main, "settings-card-layout-" + l.Code.ToLowerInvariant())).ToList();
            check(Find<TextBlock>(main, "settings-card-layout") != null && chips.All(c => c != null)
                && chips.Select(c => (string)c!.Content).SequenceEqual(CardLayouts.All.Select(CardLayouts.Label)),
                p + "List and task cards offers A · Compact rows (default), B · Tiles, C · Two panes, D · Board and Classic");
            check(chips[0]?.IsChecked == true && chips.Count(c => c?.IsChecked == true) == 1, p + "Compact rows is chosen to begin with");
            Require<RadioButton>(main, "settings-card-layout-board").IsChecked = true;
            await Idle(); await Idle();
            check(state.Settings.CardLayout == CardLayouts.Board && main.Page.Content is SettingsView
                && Require<RadioButton>(main, "settings-tab-appearance").IsChecked == true
                && Require<RadioButton>(main, "settings-card-layout-board").IsChecked == true,
                p + "Board is saved, and Settings stays on Appearance while every page is rebuilt");
            check(Find<TextBlock>(main, "settings-card-layout-about")?.Text.StartsWith(CardLayouts.Info(CardLayouts.Board).Blurb) == true,
                p + "the line under the choices describes the chosen layout");
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            await Idle();
            check(Find<ScrollViewer>(view, "board-deck") != null, p + "the Tasks page is drawn in the chosen layout at once");

            // ── A · Compact rows ──
            p = "R9 A: ";
            await Use(CardLayouts.Rows);
            var card = Require<Border>(view, ListCardId(list.Id));
            var icons = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            var progress = Find<StackPanel>(view, $"task-list-progress-{list.Id}");
            var listName = Require<Button>(view, $"edit-task-list-{list.Id}");
            check(Require<Border>(view, ListCardId(inner.Id)).ActualHeight < 60 && SameRow<Grid>(listName, icons) && progress != null
                && SameRow<Grid>(icons, progress!),
                p + "a list is one slim row: name, action icons, then counts and progress in the same row");
            // The counts and the bar step aside in a narrow window, so the active count may start where they would.
            check(progress != null && At(progress!).X > At(icons).X && At(Require<Border>(view, $"task-list-active-{list.Id}")).X >= At(progress!).X,
                p + "the icons come right after the name; the counts, the bar and the active count are at the right");
            var insideTag = Find<TextBlock>(view, $"task-list-inside-{list.Id}");
            check(insideTag != null && (card.ActualWidth < 1080
                    ? At(insideTag!).Y > At(listName).Y + 12 && At(insideTag!).X < At(icons).X
                    : Math.Abs(At(insideTag!).Y - At(listName).Y) < 12 && At(insideTag!).X > At(icons).X),
                p + "the tags are on the row when it is wide enough, and on a second line under the name when it is not");
            check(Text(Require<Border>(view, $"task-list-active-{list.Id}")) == "3", p + "the active count is 3 for three active tasks and one done");
            check(Math.Abs(At(icons).X - At(Require<StackPanel>(view, $"task-list-icons-{weekly.Id}")).X) < 1.5,
                p + "the icons of every row start in one column");
            check(Find<TextBlock>(view, $"task-list-inside-{list.Id}")?.Text.Contains("1 list inside") == true
                && Find<TextBlock>(view, $"task-list-recursive-{weekly.Id}") != null && Find<TextBlock>(view, "task-list-alarm-tag") != null
                && Find<TextBlock>(view, "task-list-default-tag") != null && Find<TextBlock>(view, "task-list-ungrouped-tag") != null
                && Find<TextBlock>(view, "lists-standing-heading") != null,
                p + "tags say what a list is: lists inside, Recursive, the default list with its alarm, Un-grouped under Always here");
            check(Find<Border>(view, ListCardId(inner.Id)) != null && Find<Button>(view, $"task-list-toggle-{list.Id}") != null,
                p + "an open arrow shows the list inside as a row of its own");
            Click(Require<Button>(view, $"task-list-toggle-{list.Id}"));
            await Idle();
            check(Find<Border>(view, ListCardId(inner.Id)) == null, p + "the arrow hides the lists inside");
            Click(Require<Button>(view, $"task-list-toggle-{list.Id}"));
            await Idle();
            check(Find<Border>(view, ListCardId(inner.Id)) != null, p + "the arrow shows them again");
            Click(Require<Button>(view, $"edit-task-list-{list.Id}"));
            await Idle();
            var editors = Application.Current.Windows.OfType<TaskListEditor>().ToList();
            check(editors.Count == 1 && view.CurrentLocation.IsOverview, p + "a click on the name opens the list's editor and does not open the list");
            foreach (var editor in editors) editor.Close();
            await Idle();
            capture(main, "r9-a-lists");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == list.Id, p + "a click anywhere else on the row opens the list");

            var plainCard = Require<Border>(view, $"task-card-{plain.Id}");
            var plainName = Require<Button>(view, $"edit-task-{plain.Id}");
            var plainActions = Require<StackPanel>(view, $"task-row-actions-{plain.Id}");
            var plainAdded = Find<TextBlock>(view, $"task-added-{plain.Id}");
            check(plainCard.ActualHeight < 58 && SameRow<Grid>(plainName, plainActions) && plainAdded != null && SameRow<Grid>(plainName, plainAdded!),
                p + "a task is one slim row: tick box, name, action icons and the day it was added");
            check(plainAdded != null && At(plainAdded!).X > At(plainActions).X && Coloured(plainAdded, "SuccessBrush"),
                p + "the day added is green and at the right of the row");
            check(Math.Abs(At(plainActions).X - At(Require<StackPanel>(view, $"task-row-actions-{later.Id}")).X) < 1.5,
                p + "the action icons of every task start in one column");
            check(Coloured(Find<TextBlock>(view, $"task-due-{overdue.Id}"), "DangerBrush") && Coloured(Find<TextBlock>(view, $"task-due-{later.Id}"), "BlueBrush")
                && Find<TextBlock>(view, $"task-due-{plain.Id}") == null,
                p + "the date is a tag: red when overdue, blue when later, none without a date");
            check(Find<TextBlock>(view, $"task-meta-{overdue.Id}")?.Text == "R9 note" && Find<Border>(view, $"task-pending-tag-{later.Id}") != null,
                p + "the note and the In Today's Pending tag are on the row");
            var laterDue = Find<TextBlock>(view, $"task-due-{later.Id}");
            var laterName = Require<Button>(view, $"edit-task-{later.Id}");
            check(laterDue != null && (Require<Border>(view, $"task-card-{later.Id}").ActualWidth < 940
                    ? At(laterDue!).Y > At(laterName).Y + 12
                    : Math.Abs(At(laterDue!).Y - At(laterName).Y) < 12 && At(laterDue!).X > At(Require<StackPanel>(view, $"task-row-actions-{later.Id}")).X),
                p + "a task's tags are on its row when it is wide enough, and on a second line when it is not");
            check(Find<TextBlock>(view, "lists-inside-heading") != null && Find<Border>(view, ListCardId(inner.Id)) != null,
                p + "the lists inside the open list are rows above its tasks");
            var tick = Require<CheckBox>(view, $"complete-task-{plain.Id}");
            tick.IsChecked = true;
            tick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle();
            var countdown = Find<Border>(view, $"done-countdown-item-{plain.Id}");
            check(DoneFlow.IsPending(DoneFlow.Key(plain)) && countdown != null
                && Ancestors(countdown!).Contains(Require<Border>(view, $"task-card-{plain.Id}"))
                && SameRow<Grid>(Require<Button>(view, $"edit-task-{plain.Id}"), countdown!),
                p + "a tick shows Moving to Done with UNDO on the same row, beside the name");
            Click(Require<Button>(view, $"done-undo-item-{plain.Id}"));
            await Idle();
            check(!DoneFlow.IsBusy(DoneFlow.Key(plain)) && state.Item(plain.Id) is { Done: false }, p + "UNDO keeps the task active");
            capture(main, "r9-a-tasks");
            Require<TextBox>(view, "workspace-search").Text = "R9 Later";
            await Idle();
            check(Find<TextBlock>(view, "search-tasks-heading") != null && Find<Border>(view, $"task-card-{later.Id}") is { } found && double.IsNaN(found.Width)
                && SameRow<Grid>(Require<Button>(view, $"edit-task-{later.Id}"), Require<StackPanel>(view, $"task-row-actions-{later.Id}"))
                && Find<Button>(view, $"task-list-badge-{later.Id}") != null,
                p + "a search shows its tasks as rows too, each with its list");
            Require<TextBox>(view, "workspace-search").Text = "";
            await Idle();

            // Buttons side Right and icons on hover follow the same settings as before.
            state.UpdateSettingsQuiet(s => s with { ButtonsSide = ButtonSides.Right });
            await Use(CardLayouts.Rows);
            icons = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            check(At(icons).X > At(Require<StackPanel>(view, $"task-list-progress-{list.Id}")).X,
                p + "Buttons side Right: a list's icons go to the right edge of its row");
            state.UpdateSettingsQuiet(s => s with { ButtonsSide = ButtonSides.Left, ActionIcons = ActionIconModes.OnHover });
            await Use(CardLayouts.Rows);
            icons = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            card = Require<Border>(view, ListCardId(list.Id));
            Require<TextBox>(view, "workspace-search").Focus();
            await Idle();
            check(icons.Opacity == (card.IsMouseOver ? 1 : 0), p + "Action icons › When you point at a row hides the icons of the other rows");
            state.UpdateSettingsQuiet(s => s with { ActionIcons = ActionIconModes.Always });

            // ── B · Tiles ──
            p = "R9 B: ";
            await Use(CardLayouts.Tiles);
            var tile = Require<Border>(view, ListCardId(list.Id));
            check(tile.Width == 330 && VisualTreeHelper.GetParent(tile) is WrapPanel, p + "a list is a tile in a wrapping row");
            var pendingTile = Require<Border>(view, ListCardId(pendingId));
            var looseTile = Require<Border>(view, ListCardId(TaskLists.UngroupedId));
            check(Math.Abs(At(pendingTile).Y - At(looseTile).Y) < 1.5 && At(looseTile).X > At(pendingTile).X + 300,
                p + "tiles sit side by side: Today's Pending and Un-grouped share the first row");
            var ring = Find<Grid>(view, $"task-list-progress-{list.Id}");
            check(ring != null && Descendants(ring!).OfType<TextBlock>().Any(t => t.Text == "25%"), p + "the ring reads 25% for one of four done");
            var next = Find<StackPanel>(view, $"task-list-next-{list.Id}");
            var nextWords = next == null ? new List<string>() : Descendants(next).OfType<TextBlock>().Select(t => t.Text).ToList();
            check(nextWords.Count(w => w.StartsWith("R9 ")) == 2 && nextWords.Contains("+ 1 more") && !nextWords.Contains(done.Title),
                p + "the tile names the next two pending tasks and counts the rest");
            icons = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            check(At(icons).Y > At(Require<Button>(view, $"edit-task-list-{list.Id}")).Y + 40 && Ancestors(icons).Contains(tile),
                p + "the action icons run along the bottom of the tile");
            if (Find<Border>(view, ListCardId(inner.Id)) == null) { Click(Require<Button>(view, $"task-list-toggle-{list.Id}")); await Idle(); }
            check(Find<Border>(view, ListCardId(inner.Id)) != null && Find<TextBlock>(view, $"task-list-path-{inner.Id}")?.Text.Contains(list.Name) == true
                && Find<Button>(view, $"task-list-toggle-{list.Id}") != null,
                p + "a list inside another list is a tile that says where it is, shown and hidden from its parent's tile");
            capture(main, "r9-b-lists");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            var taskTile = Require<Border>(view, $"task-card-{plain.Id}");
            plainAdded = Find<TextBlock>(view, $"task-added-{plain.Id}");
            check(view.CurrentLocation.ListId == list.Id && taskTile.Width == 360 && VisualTreeHelper.GetParent(taskTile) is WrapPanel,
                p + "inside a list every task is a card in a wrapping row");
            var tileActions = Require<StackPanel>(view, $"task-row-actions-{plain.Id}");
            check(plainAdded != null && At(plainAdded!).Y > At(Require<Button>(view, $"edit-task-{plain.Id}")).Y + 10
                && Ancestors(tileActions).Contains(taskTile) && At(tileActions).Y > At(plainAdded!).Y + 10,
                p + "the task card has the day added under the name and its icons alone on the last line");
            var busyActions = Require<StackPanel>(view, $"task-row-actions-{later.Id}");
            var busyTile = Require<Border>(view, $"task-card-{later.Id}");
            check(busyActions.TranslatePoint(new Point(busyActions.ActualWidth, 0), busyTile).X <= busyTile.ActualWidth
                && Find<TextBlock>(view, $"task-added-{later.Id}") is { } busyAdded
                && busyAdded.TranslatePoint(new Point(busyAdded.ActualWidth, 0), busyTile).X <= busyTile.ActualWidth,
                p + "a dated task's icons and its day added both fit inside the card");
            capture(main, "r9-b-tasks");

            // ── C · Two panes ──
            p = "R9 C: ";
            await Use(CardLayouts.Panes);
            var pane = Find<Border>(view, "list-pane");
            check(pane is { IsVisible: true } && Find<Border>(view, "panes-choose") != null && Find<Border>(view, ListCardId(list.Id)) == null,
                p + "the Tasks page shows the list tree on the left and asks to choose a list");
            check(Find<Button>(view, $"open-task-list-{pendingId}") != null && Find<Button>(view, $"open-task-list-{TaskLists.UngroupedId}") != null
                && Find<Button>(view, $"open-task-list-{inner.Id}") is { } innerRow && innerRow.Margin.Left == 18
                && Find<Button>(view, "panes-new-list") != null,
                p + "the tree has Today's Pending, Un-grouped, every list with the lists inside it one step in, and New list");
            capture(main, "r9-c-lists");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            pane = Find<Border>(view, "list-pane");
            bool Marked(long id) => Find<Button>(view, $"open-task-list-{id}")?.Background is SolidColorBrush b
                && b.Color == ((SolidColorBrush)Ui.Res("AccentSoftBrush")).Color;
            check(view.CurrentLocation.ListId == list.Id && pane is { IsVisible: true } && Marked(list.Id) && !Marked(weekly.Id),
                p + "a click opens the list on the right; the tree stays and marks the open list");
            var paneCard = Require<Border>(view, $"task-card-{plain.Id}");
            plainAdded = Find<TextBlock>(view, $"task-added-{plain.Id}");
            check(pane != null && At(paneCard).X >= pane!.ActualWidth && SameRow<WrapPanel>(Require<Button>(view, $"edit-task-{plain.Id}"), Require<StackPanel>(view, $"task-row-actions-{plain.Id}"))
                && plainAdded != null && At(plainAdded!).Y > At(Require<Button>(view, $"edit-task-{plain.Id}")).Y + 10,
                p + "the tasks are two-line cards on the right: name and icons, then the tags and the day added");
            var paneActions = Require<StackPanel>(view, $"task-row-actions-{later.Id}");
            var paneBusy = Require<Border>(view, $"task-card-{later.Id}");
            check(paneActions.TranslatePoint(new Point(paneActions.ActualWidth, 0), paneBusy).X <= paneBusy.ActualWidth,
                p + "a dated task's icons stay inside its card beside the tree");
            check(Find<TextBlock>(view, "lists-inside-heading") == null && Find<TextBlock>(view, "lists-all-heading") != null,
                p + "the lists inside are in the tree, so they are not repeated above the tasks");
            Click(Require<Button>(view, $"open-task-list-{weekly.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == weekly.Id && Marked(weekly.Id) && !Marked(list.Id), p + "another list opens from the tree without going back");
            capture(main, "r9-c-tasks");
            Require<TextBox>(view, "workspace-search").Text = "R9";
            await Idle();
            check(Find<Border>(view, "list-pane") == null && Find<Border>(view, ListCardId(list.Id)) != null, p + "a search has its own page, with the lists as rows");
            Require<TextBox>(view, "workspace-search").Text = "";
            await Idle();
            check(Find<Border>(view, "list-pane") != null, p + "the tree is back when the search is cleared");

            // ── D · Board ──
            p = "R9 D: ";
            await Use(CardLayouts.Board);
            var board = Find<ScrollViewer>(view, "board-deck");
            var column = Require<Border>(view, $"board-column-{list.Id}");
            var first = Require<Border>(view, $"board-column-{pendingId}");
            var second = Require<Border>(view, $"board-column-{TaskLists.UngroupedId}");
            check(board != null && column.Width == 330 && At(first).X < At(second).X && At(second).X < At(column).X
                && Math.Abs(At(first).Y - At(column).Y) < 1.5,
                p + "every list is a column: Today's Pending, Un-grouped, then the lists, side by side");
            bool InColumn(Border host, long taskId) => Descendants(host).OfType<Border>().Any(b => AutomationProperties.GetAutomationId(b) == $"task-card-{taskId}");
            check(InColumn(column, overdue.Id) && InColumn(column, later.Id) && InColumn(column, plain.Id) && !InColumn(column, done.Id)
                && !InColumn(column, deep.Id),
                p + "a column shows its own active tasks as small cards");
            // Today's Pending shows its first tasks only, so the reference is looked for when it is among them.
            bool pendingShowsAll = ItemsView.ListMembers(pendingId).Count(i => !i.Done) <= CardLayouts.BoardPreview;
            check((InColumn(first, later.Id) || !pendingShowsAll) && !InColumn(first, plain.Id), p + "a task that is also in Today's Pending shows in both columns");
            check(Find<Button>(view, $"board-more-{list.Id}") is { } rest && Descendants(rest).OfType<TextBlock>().Any(t => t.Text == "1 done")
                && Find<Button>(view, $"board-add-{list.Id}") != null && Find<TextBlock>(view, $"board-empty-{weekly.Id}")?.Text == "No tasks yet",
                p + "under the cards: what is not shown, Add task, and No tasks yet for an empty list");
            var smallCard = Descendants(column).OfType<Border>().First(b => AutomationProperties.GetAutomationId(b) == $"task-card-{later.Id}");
            var smallActions = Descendants(smallCard).OfType<StackPanel>().First(s => AutomationProperties.GetAutomationId(s) == $"task-row-actions-{later.Id}");
            check(smallActions.TranslatePoint(new Point(smallActions.ActualWidth, 0), smallCard).X <= smallCard.ActualWidth,
                p + "a dated task's icons fit inside its small card");
            check(Find<Border>(view, $"board-column-{inner.Id}") is { } innerColumn && InColumn(innerColumn, deep.Id)
                && Find<TextBlock>(view, $"task-list-path-{inner.Id}")?.Text.Contains(list.Name) == true
                && Find<StackPanel>(view, $"task-list-icons-{list.Id}") != null && Find<Button>(view, $"edit-task-list-{list.Id}") != null,
                p + "a list inside another list is a column that says where it is; every column has the name to edit and the icons");
            capture(main, "r9-d-lists");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == list.Id && Find<ScrollViewer>(view, "board-deck") == null
                && Require<Border>(view, $"task-card-{plain.Id}").ActualHeight < 58 && Find<TextBlock>(view, "lists-inside-heading") != null,
                p + "Open shows the whole list: its tasks as compact rows, with the lists inside above them");
            capture(main, "r9-d-tasks");

            // ── Classic, and the other designs ──
            p = "R9 Classic: ";
            await Use(CardLayouts.Classic);
            check(Find<Border>(view, ListCardId(list.Id)) == null && Find<WrapPanel>(view, $"task-list-progress-{list.Id}") != null
                && Find<Button>(view, $"open-task-list-{list.Id}") != null,
                p + "Classic draws the list cards of 2.45");
            state.UpdateSettingsQuiet(s => s with { CardLayout = CardLayouts.Tiles });
            foreach (var design in new[] { Designs.Board, Designs.Command, Designs.Hub })
            {
                ItemsView.CommandView = ItemsView.AllView;
                main.ChooseDesign(design);
                main.Go(main.TasksTab);
                await Idle();
                view = (ItemsView)main.Page.Content;
                view.ShowTaskLists();
                await Idle();
                check(Find<Border>(view, ListCardId(list.Id)) == null && Find<Button>(view, $"open-task-list-{list.Id}") != null
                    && Find<Border>(view, "list-pane") == null && Find<ScrollViewer>(view, "board-deck") == null,
                    $"R9 design {Designs.Info(design).Letter}: keeps its own list cards, whatever layout is chosen for design A");
            }
        }
        finally
        {
            DoneFlow.CancelAll();
            foreach (var editor in Application.Current.Windows.OfType<TaskListEditor>().ToList()) editor.Close();
            state.Restore(snapshot);
            state.UpdateSettingsQuiet(s => s with { CardLayout = CardLayouts.Default });
            main.ChooseDesign(designBefore);
            main.Go(main.TasksTab);
            await Idle();
        }
    }

    private static async Task OpenSettings(MainWindow main, string tab)
    {
        main.Go(main.SettingsTab);
        await Idle();
        Require<RadioButton>(main, "settings-tab-" + tab.ToLowerInvariant()).IsChecked = true;
        await Idle();
    }

    private static string Text(DependencyObject root) => string.Concat(Descendants(root).OfType<TextBlock>().Select(t => t.Text));
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static T Require<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Find<T>(root, id) ?? throw new InvalidOperationException($"R9 control not found: {id}");
    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id);
    /// <summary>True when <paramref name="b"/> lies inside the nearest row panel around <paramref name="a"/> (rows end at the page's scroll area).</summary>
    private static bool SameRow<TPanel>(DependencyObject a, DependencyObject b) where TPanel : Panel
    {
        var row = Ancestors(a).TakeWhile(x => x is not ScrollViewer).OfType<TPanel>().FirstOrDefault();
        return row != null && Ancestors(b).Contains(row);
    }
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var x = VisualTreeHelper.GetParent(node); x != null; x = VisualTreeHelper.GetParent(x)) yield return x;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static async Task Idle() { await Task.Delay(60); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
}
