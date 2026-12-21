using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// 2.46 (round 9, approved 20 Dec 2026): the four layouts for list cards and task cards, chosen in Settings →
/// Appearance → List and task cards. Runs in the Windows smoke-test process after <see cref="TaskWorkspaceSmoke"/>,
/// whose checks were written for the cards of 2.45 and run on the Classic choice.
/// Round 10: the round selection box, two-line task titles with trailing labels, and the action row on hover or focus.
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
            Phone = s.Phone with { TasksMoveDelaySec = 8, DeleteStyle = "UNDO" },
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
        bool Shown(FrameworkElement? element) => element is { IsVisible: true, ActualWidth: > 0 };
        double Middle(FrameworkElement element) => At(element).Y + element.ActualHeight / 2;
        // The parts that are shown stand on one line: their middles are level.
        bool SameLine(params FrameworkElement?[] parts)
        {
            var shown = parts.Where(Shown).Select(part => Middle(part!)).ToList();
            return shown.Count > 0 && shown.Max() - shown.Min() < 10;
        }
        // The upper part starts at or after the end of the lower one's line.
        bool Under(FrameworkElement lower, FrameworkElement upper) => Shown(lower) && Shown(upper) && Middle(lower) - Middle(upper) >= 14;
        bool Inside(FrameworkElement part, FrameworkElement host) =>
            part.TranslatePoint(new Point(0, 0), host).X >= -0.5 && part.TranslatePoint(new Point(part.ActualWidth, 0), host).X <= host.ActualWidth + 0.5;
        // One line that fits: every tag that is shown ends inside the card, and the "+n" tag counts exactly the tags that are not.
        string fitNote = "";
        string Measured(bool ok) => ok ? "" : $" [{fitNote}]";
        bool LineFits(string cardId, string moreId)
        {
            fitNote = "the card or its +n tag was not found";
            var host = Find<Border>(view, cardId);
            var more = Find<Border>(view, moreId);
            if (host == null || more == null || VisualTreeHelper.GetParent(more) is not StackPanel tags) return false;
            var others = tags.Children.OfType<FrameworkElement>().Where(tag => tag != more).ToList();
            int hidden = others.Count(tag => tag.Visibility != Visibility.Visible);
            string count = (more.Child as TextBlock)?.Text ?? "";
            // What was measured, said beside a failed check: the run cannot be looked at.
            double End(FrameworkElement part) => Math.Round(part.TranslatePoint(new Point(part.ActualWidth, 0), host).X);
            fitNote = $"card {Math.Round(host.ActualWidth)} wide; tags end at {string.Join(", ", others.Where(tag => tag.IsVisible).Select(End))}; "
                + $"{hidden} folded; +n {(more.IsVisible ? $"\"{count}\" ends at {End(more)}" : "not shown")}; tooltip {(more.ToolTip is string { Length: > 0 } ? "yes" : "no")}";
            return others.Where(tag => tag.IsVisible).All(tag => Inside(tag, host))
                && (hidden == 0 ? !more.IsVisible : more.IsVisible && count == "+" + hidden && Inside(more, host) && more.ToolTip is string { Length: > 0 });
        }
        bool Coloured(TextBlock? text, string brush) => text?.Foreground is SolidColorBrush ink && ink.Color == ((SolidColorBrush)Ui.Res(brush)).Color;
        // Task labels flow after the title. In a narrow pane each label must still be visible and inside the card.
        bool TaskFits(long id, Border? host = null)
        {
            host ??= Require<Border>(view, $"task-card-{id}");
            var facts = Require<Panel>(host, $"task-facts-{id}");
            var parts = new List<string> { "edit-task", "task-added" };
            if (id == later.Id || id == overdue.Id) parts.Add("task-due");
            if (id == later.Id) parts.Add("task-pending-tag");
            if (id == overdue.Id) parts.Add("task-meta");
            foreach (string part in parts)
            {
                var element = Find<FrameworkElement>(facts, $"{part}-{id}");
                fitNote = $"{part} in a {host.ActualWidth:0} x {host.ActualHeight:0} card";
                if (element == null || !Shown(element) || element.ActualHeight <= 0 || !Inside(element, host)
                    || element.TranslatePoint(new Point(0, element.ActualHeight), host).Y > host.ActualHeight + 0.5) return false;
            }
            return true;
        }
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
            var icons = Require<Panel>(view, $"task-list-icons-{list.Id}");
            var listName = Require<Button>(view, $"edit-task-list-{list.Id}");
            var activeTag = Require<TextBlock>(view, $"task-list-active-{list.Id}");
            var doneTag = Require<TextBlock>(view, $"task-list-done-{list.Id}");
            var progress = Find<StackPanel>(view, $"task-list-progress-{list.Id}");
            check(SameLine(listName, activeTag, doneTag, progress) && At(activeTag).X > At(listName).X && At(doneTag).X > At(activeTag).X
                && (!Shown(progress) || At(progress!).X > At(doneTag).X),
                p + "a list has its facts on one line, left to right: name, active, done, progress");
            check(activeTag.Text == "3 active" && doneTag.Text == "✓ 1 done"
                && (!Shown(progress) || Descendants(progress!).OfType<TextBlock>().Any(t => t.Text == "25%")),
                p + "three active tasks and one done read 3 active, ✓ 1 done and 25%");
            check(Under(icons, listName) && Math.Abs(At(icons).X - At(listName).X) < 4,
                p + "the action icons are on the line below, left aligned under the name");
            var innerActive = Require<TextBlock>(view, $"task-list-active-{inner.Id}");
            check(Math.Abs(At(activeTag).X - At(Require<TextBlock>(view, $"task-list-active-{pendingId}")).X) < 1.5
                && Math.Abs(At(activeTag).X - At(innerActive).X) < 1.5
                && Math.Abs(At(activeTag).X - At(Require<TextBlock>(view, $"task-list-empty-{weekly.Id}")).X) < 1.5,
                p + "the counts of every list start in one column, also for a list inside a list");
            check(Find<TextBlock>(view, $"task-list-empty-{weekly.Id}")?.Text == "No tasks yet" && Find<TextBlock>(view, $"task-list-active-{weekly.Id}") == null
                && Find<StackPanel>(view, $"task-list-progress-{weekly.Id}") == null && Find<TextBlock>(view, $"task-list-done-{inner.Id}") == null,
                p + "a list without tasks reads No tasks yet with no bar, and 0 done is never shown");
            check(Find<TextBlock>(view, $"task-list-inside-{list.Id}")?.Text.Contains("1 list inside") == true
                && Find<TextBlock>(view, $"task-list-recursive-{weekly.Id}") != null && Find<TextBlock>(view, "task-list-alarm-tag") != null
                && Find<TextBlock>(view, "task-list-default-tag") != null && Find<TextBlock>(view, "task-list-ungrouped-tag") != null
                && Find<TextBlock>(view, "lists-standing-heading") != null,
                p + "tags say what a list is: lists inside, Recursive, the default list with its alarm, Un-grouped under Always here");
            check(new[] { pendingId, TaskLists.UngroupedId, list.Id, inner.Id, weekly.Id }.All(id => LineFits(ListCardId(id), $"task-list-more-{id}")),
                p + "a line never wraps: the tags that do not fit fold into +n, and nothing runs past the card");
            check(Find<Border>(view, ListCardId(inner.Id)) != null && Find<Button>(view, $"task-list-toggle-{list.Id}") != null,
                p + "an open arrow shows the list inside as a card of its own");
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
            check(view.CurrentLocation.ListId == list.Id, p + "a click anywhere else on the card opens the list");

            var alwaysHeading = Require<Panel>(view, "current-list-heading");
            double alwaysHeadingHeight = alwaysHeading.ActualHeight;
            var alwaysBar = Require<Border>(alwaysHeading, "current-list-icon-line");
            check(alwaysBar is { Opacity: 1, IsHitTestVisible: true }
                && Under(alwaysBar, Require<TextBlock>(alwaysHeading, "current-list-count"))
                && Math.Abs(At(alwaysBar).X - At(Require<Button>(alwaysHeading, "edit-current-list-name")).X) < 4,
                "Open list: Always shown places the toolbar below the counts, aligned with the title");

            var plainName = Require<Button>(view, $"edit-task-{plain.Id}");
            var plainActions = Require<Panel>(view, $"task-row-actions-{plain.Id}");
            var plainAdded = Find<TextBlock>(view, $"task-added-{plain.Id}");
            var laterName = Require<Button>(view, $"edit-task-{later.Id}");
            var laterDue = Find<TextBlock>(view, $"task-due-{later.Id}");
            var laterAdded = Find<TextBlock>(view, $"task-added-{later.Id}");
            double alwaysHeight = Require<Border>(view, $"task-card-{later.Id}").ActualHeight;
            check(Require<Border>(view, $"task-icon-line-{later.Id}") is { Opacity: 1, IsHitTestVisible: true }
                && Under(Require<Panel>(view, $"task-row-actions-{later.Id}"), laterName),
                "#100: Always shown keeps the action row below the title without waiting for hover");
            check(plainAdded != null && SameLine(plainName, plainAdded) && Under(plainActions, plainName) && Math.Abs(At(plainActions).X - At(plainName).X) < 4,
                p + "a task has one line with its name and the day added, and its action icons on the line below, left aligned");
            check(laterDue != null && laterAdded != null && SameLine(laterName, laterDue, laterAdded)
                && At(laterDue!).X > At(laterName).X && At(laterAdded!).X > At(laterDue!).X,
                p + "a dated task reads left to right: name, due date, day added");
            check(plainAdded != null && laterAdded != null && At(plainAdded).X < At(laterAdded).X
                && At(plainAdded).X >= At(plainName).X + plainName.ActualWidth - 1 && Coloured(plainAdded, "SuccessBrush"),
                p + "the green day added follows a short name without an empty due-date column");
            check(Coloured(Find<TextBlock>(view, $"task-due-{overdue.Id}"), "DangerBrush") && Coloured(laterDue, "BlueBrush")
                && Find<TextBlock>(view, $"task-due-{plain.Id}") == null && laterDue != null && VisualTreeHelper.GetParent(laterDue) is Grid { Children.Count: 2 },
                p + "the date is a tag with a small calendar: red when overdue, blue when later, none without a date");
            check(Find<TextBlock>(view, $"task-meta-{overdue.Id}")?.Text == "R9 note" && Find<Border>(view, $"task-pending-tag-{later.Id}") != null
                && new[] { overdue.Id, later.Id, plain.Id }.All(id => TaskFits(id)),
                p + "the note and In Today's Pending are visible with the dates inside the card");
            check(Find<TextBlock>(view, "lists-inside-heading") != null && Find<Border>(view, ListCardId(inner.Id)) != null,
                p + "the lists inside the open list are cards above its tasks");

            // The box selects; Done is an icon.
            var quickPending = Require<CheckBox>(view, "quick-task-also-pending");
            check(RoundBox(Require<CheckBox>(view, $"select-task-{plain.Id}"), false)
                && RoundBox(Require<CheckBox>(view, "deck-select-all"), false)
                && RoundBox(quickPending, quickPending.IsChecked),
                "#99: empty selection circles and the labelled quick-add checkbox use the same round template");
            check(Find<CheckBox>(view, $"complete-task-{plain.Id}") == null && Find<CheckBox>(view, $"select-task-{plain.Id}") is { IsChecked: false }
                && Find<Button>(view, $"task-done-{plain.Id}") != null && At(Require<Button>(view, $"task-done-{plain.Id}")).X <= At(plainActions).X + 8,
                p + "the box on a task selects it; Done is the first icon on the line below");
            var bar = Find<Border>(view, "deck-select-bar");
            check(bar != null && At(bar!).Y < At(Require<Border>(view, $"task-card-{overdue.Id}")).Y && Find<TextBlock>(view, "deck-select-text")?.Text == "3 active tasks"
                && Find<TextBlock>(view, "deck-select-hint") != null && Find<Panel>(view, "deck-bulk-actions") == null
                && Find<CheckBox>(view, "deck-select-all") is { IsChecked: false },
                p + "the line above the cards is there before anything is ticked: 3 active tasks and how to select");
            double before = At(Require<Border>(view, $"task-card-{plain.Id}")).Y;
            Tick(Require<CheckBox>(view, $"select-task-{plain.Id}"));
            await Idle();
            var picked = Require<Border>(view, $"task-card-{plain.Id}");
            check(RoundBox(Require<CheckBox>(view, $"select-task-{plain.Id}"), true)
                && RoundBox(Require<CheckBox>(view, "deck-select-all"), null)
                && RoundBox(Require<CheckBox>(view, $"select-task-{later.Id}"), false),
                "#99: selecting one task shows a tick, a mixed-state dash for Select all, and an empty circle on the next task");
            check(ItemsView.Picked.SequenceEqual(new[] { plain.Id }) && Find<CheckBox>(view, $"select-task-{plain.Id}") is { IsChecked: true }
                && picked.Background is SolidColorBrush tint && tint.Color == ((SolidColorBrush)Ui.Res("AccentSoftBrush")).Color
                && Find<TextBlock>(view, "deck-select-text")?.Text == "1 selected",
                p + "a tick selects the card: it is tinted and the line above reads 1 selected");
            check(Math.Abs(At(picked).Y - before) < 1.5, p + "the cards do not jump when the first one is ticked");
            check(new[] { "done", "today", "topending", "move", "delete" }.All(a => Find<Button>(view, "deck-bulk-" + a) != null)
                && Find<Button>(view, "deck-select-clear") != null && Find<TextBlock>(view, "deck-select-hint") == null
                && Find<Panel>(view, "deck-bulk-actions") != null && Find<CheckBox>(view, "deck-select-all")?.IsChecked == null,
                p + "with a card selected the line offers Done, Move to today, Copy to Today's Pending, Move, Delete and Clear");
            Tick(Require<CheckBox>(view, "deck-select-all"));
            await Idle();
            check(ItemsView.Picked.Count == 3 && Find<TextBlock>(view, "deck-select-text")?.Text == "3 selected"
                && Find<CheckBox>(view, "deck-select-all") is { IsChecked: true } && Find<CheckBox>(view, $"select-task-{overdue.Id}") is { IsChecked: true },
                p + "the box above the cards selects every task shown");
            var keep = new[] { state.Item(overdue.Id)!, state.Item(later.Id)!, state.Item(plain.Id)! };
            Click(Require<Button>(view, "deck-bulk-done"));
            await Idle();
            check(keep.All(i => DoneFlow.IsPending(DoneFlow.Key(i))) && Find<TextBlock>(view, "deck-select-text")?.Text == "Moving 3 tasks to Done"
                && Find<Button>(view, "deck-bulk-undo") != null && Find<Panel>(view, "deck-bulk-actions") == null,
                p + "Done for the selected tasks starts one countdown for all: Moving 3 tasks to Done, with one UNDO");
            var countdown = Find<Border>(view, $"done-countdown-item-{plain.Id}");
            check(countdown != null && Ancestors(countdown!).Contains(Require<Border>(view, $"task-card-{plain.Id}"))
                && Under(countdown!, Require<Button>(view, $"edit-task-{plain.Id}")),
                p + "each of those cards shows Moving to Done on its icon line");
            Click(Require<Button>(view, "deck-bulk-undo"));
            await Idle();
            check(keep.All(i => !DoneFlow.IsBusy(DoneFlow.Key(i)) && state.Item(i.Id) is { Done: false }) && ItemsView.Picked.Count == 3,
                p + "the one UNDO keeps all three active, still selected");
            Click(Require<Button>(view, "deck-bulk-topending"));
            await Idle();
            check(keep.All(i => TaskLists.InPending(state.Item(i.Id)!, state.Settings.TaskLists)) && Find<Button>(view, "deck-bulk-topending") == null,
                p + "Copy to Today's Pending adds the references that were missing; the icon leaves when every task is there");
            Click(Require<Button>(view, "deck-bulk-move"));
            await Idle();
            var movers = Application.Current.Windows.OfType<MoveTaskWindow>().ToList();
            check(movers.Count == 1 && movers[0].Title.Contains("3 tasks"), p + "Move opens one popup for the three tasks");
            foreach (var mover in movers) mover.Close();
            await Idle();
            Click(Require<Button>(view, "deck-select-clear"));
            await Idle();
            check(ItemsView.Picked.Count == 0 && Find<TextBlock>(view, "deck-select-text")?.Text == "3 active tasks", p + "Clear empties the selection");
            // Esc inside an open list: the selection goes first, the step back only with the next Esc.
            Tick(Require<CheckBox>(view, $"select-task-{plain.Id}"));
            await Idle();
            bool escaped = view.HandleWorkspaceShortcut(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None, view);
            await Idle();
            view = (ItemsView)main.Page.Content;
            check(escaped && ItemsView.Picked.Count == 0 && view.CurrentLocation.ListId == list.Id && Find<Border>(view, $"task-card-{plain.Id}") != null,
                p + "Esc clears the selection and stays in the open list");
            // Without a countdown, Done for the selection is saved at once; its Undo writes a newer change, so a
            // sync in between cannot bring Done back.
            state.UpdateSettingsQuiet(s => s with { Phone = s.Phone with { TasksMoveDelaySec = 0 } });
            Tick(Require<CheckBox>(view, "deck-select-all"));
            await Idle();
            int saves = 0;
            void Saved() => saves++;
            state.Changed += Saved;
            Click(Require<Button>(view, "deck-bulk-done"));
            state.Changed -= Saved;
            await Idle();
            var doneAtOnce = state.Item(plain.Id);
            bool allDone = keep.All(i => state.Item(i.Id) is { Done: true });
            if (Find<Button>(view, "message-undo") is { IsVisible: true } undoAll) Click(undoAll);
            await Idle();
            check(doneAtOnce is { Done: true } && state.Item(plain.Id) is { Done: false } undone && undone.UpdatedAt > doneAtOnce.UpdatedAt,
                p + "with no countdown, Done for the selection is saved at once and its Undo is a newer change");
            check(allDone && saves == 1 && keep.All(i => state.Item(i.Id) is { Done: false }),
                p + "Done for three selected tasks is one save, and its Undo brings all three back" + (saves == 1 ? "" : $" [{saves} saves]"));
            state.UpdateSettingsQuiet(s => s with { Phone = s.Phone with { TasksMoveDelaySec = 8 } });
            ItemsView.ClearPicked();
            await Idle();
            Tick(Require<CheckBox>(view, $"select-task-{plain.Id}"));
            await Idle();
            Click(Require<Button>(view, "deck-bulk-delete"));
            await Idle();
            check(state.Item(plain.Id) is { DeletedAt: not null } && state.Item(overdue.Id) is { DeletedAt: null } && ItemsView.Picked.Count == 0
                && Find<TextBlock>(view, "deck-select-text")?.Text == "2 active tasks",
                p + "Delete moves only the selected task to the Bin");
            state.UpsertMany(keep);
            await Idle();
            check(state.Item(plain.Id) is { DeletedAt: null } && !TaskLists.InPending(state.Item(plain.Id)!, state.Settings.TaskLists)
                && Find<Border>(view, $"task-card-{plain.Id}") != null, "R9 test: the three tasks are as they were before the actions");

            Click(Require<Button>(view, $"task-done-{plain.Id}"));
            await Idle();
            countdown = Find<Border>(view, $"done-countdown-item-{plain.Id}");
            check(DoneFlow.IsPending(DoneFlow.Key(plain)) && countdown != null
                && Ancestors(countdown!).Contains(Require<Border>(view, $"task-card-{plain.Id}"))
                && Under(countdown!, Require<Button>(view, $"edit-task-{plain.Id}")) && Find<Button>(view, "deck-bulk-undo") == null,
                p + "the Done icon of one card shows Moving to Done with UNDO on that card's icon line");
            Click(Require<Button>(view, $"done-undo-item-{plain.Id}"));
            await Idle();
            check(!DoneFlow.IsBusy(DoneFlow.Key(plain)) && state.Item(plain.Id) is { Done: false }, p + "UNDO keeps the task active");
            capture(main, "r9-a-tasks");
            Require<TextBox>(view, "workspace-search").Text = "R9 Later";
            await Idle();
            check(!Require<StackPanel>(view, "current-list-icons").IsVisible
                && Require<TextBlock>(view, "current-list-count") is { IsVisible: true, Opacity: 1 },
                "Open list: search hides list actions and keeps its results summary visible");
            check(Find<TextBlock>(view, "search-tasks-heading") != null && Find<Border>(view, $"task-card-{later.Id}") is { } found && double.IsNaN(found.Width)
                && Under(Require<Panel>(view, $"task-row-actions-{later.Id}"), Require<Button>(view, $"edit-task-{later.Id}"))
                && Find<Button>(view, $"task-list-badge-{later.Id}") != null && Find<TextBlock>(view, "deck-select-text")?.Text == "1 task",
                p + "a search shows its tasks the same way, each with its list, under the select line");
            Require<TextBox>(view, "workspace-search").Text = "";
            await Idle();

            // Size the sample to the actual font and window so it spills a short way onto a second line.
            var saved = state.Item(later.Id)!;
            var titleText = (TextBlock)Require<Button>(view, $"edit-task-{later.Id}").Content;
            var initialWidth = Require<Panel>(view, $"task-facts-{later.Id}").ActualWidth;
            double singleLine = titleText.ActualHeight;
            int repeats = (int)Math.Ceiling(initialWidth * 1.1 / Math.Max(1, titleText.ActualWidth));
            string twoLines = string.Join(" ", Enumerable.Repeat(saved.Title, repeats));
            state.Upsert(saved with { Title = twoLines });
            await Idle();
            laterName = Require<Button>(view, $"edit-task-{later.Id}");
            titleText = (TextBlock)laterName.Content;
            laterDue = Require<TextBlock>(view, $"task-due-{later.Id}");
            check(titleText.ActualHeight > singleLine * 1.5 && laterName.ActualWidth > initialWidth * .9
                && At(laterDue).X > At(laterName).X && Middle(laterDue) > Middle(laterName)
                && Middle(laterDue) < At(laterName).Y + laterName.ActualHeight && TaskFits(later.Id),
                "#100: the name uses the full first line and the date follows the final word on line two");
            double twoLineHeight = titleText.ActualHeight;
            string fullTitle = string.Join(" ", Enumerable.Repeat(twoLines, 4));
            state.Upsert(saved with { Title = fullTitle });
            await Idle();
            double titleWindow = main.Width;
            foreach (double width in new[] { titleWindow, main.MinWidth, titleWindow })
            {
                main.Width = width;
                await Idle();
                view = (ItemsView)main.Page.Content;
                laterName = Require<Button>(view, $"edit-task-{later.Id}");
                titleText = (TextBlock)laterName.Content;
                var facts = Require<Panel>(view, $"task-facts-{later.Id}");
                laterDue = Require<TextBlock>(view, $"task-due-{later.Id}");
                check(Math.Abs(titleText.ActualHeight - twoLineHeight) < 1.5 && titleText.TextWrapping == TextWrapping.Wrap
                    && titleText.TextTrimming != TextTrimming.None && laterName.ActualWidth > facts.ActualWidth * .9
                    && (width == titleWindow ? Math.Abs(facts.ActualWidth - initialWidth) < 2 : facts.ActualWidth < initialWidth)
                    && At(laterDue).Y >= At(laterName).Y + laterName.ActualHeight - 1 && TaskFits(later.Id)
                    && (Equals(laterName.ToolTip, fullTitle) || Equals(titleText.ToolTip, fullTitle)),
                    $"#100: at {width:0} px the two-line limit excludes all labels and keeps the full tooltip"
                    + $" [title {titleText.ActualWidth:0} x {titleText.ActualHeight:0}, facts {facts.ActualWidth:0}, date {At(laterDue).Y:0}]");
            }
            capture(main, "task-two-line-title");
            Click(laterName);
            await Idle();
            var fullEditor = Application.Current.Windows.OfType<ItemEditor>().Single();
            check(Require<TextBox>(fullEditor, "task-editor-title").Text == fullTitle, "#100: clicking the trimmed title opens the complete text");
            fullEditor.Close();
            state.Upsert(saved);
            await Idle();

            // Buttons side Right and icons on hover follow the same settings as before.
            state.UpdateSettingsQuiet(s => s with { ButtonsSide = ButtonSides.Right });
            await Use(CardLayouts.Rows);
            icons = Require<Panel>(view, $"task-list-icons-{list.Id}");
            listName = Require<Button>(view, $"edit-task-list-{list.Id}");
            card = Require<Border>(view, ListCardId(list.Id));
            check(Under(icons, listName) && At(icons).X > At(listName).X + 80 && Inside(icons, card),
                p + "Buttons side Right: the icon line goes to the right edge of the card; the facts stay on the left");
            var instant = new CardActionSettings { Fade = false, ShowDelayMs = 0, HideDelayMs = 0 };
            state.UpdateSettingsQuiet(s => s with { ButtonsSide = ButtonSides.Left, ActionIcons = ActionIconModes.OnHover, CardActions = instant });
            await Use(CardLayouts.Rows);
            icons = Require<Panel>(view, $"task-list-icons-{list.Id}");
            card = Require<Border>(view, ListCardId(list.Id));
            Require<TextBox>(view, "workspace-search").Focus();
            await Idle();
            check(icons.Opacity == (card.IsMouseOver ? 1 : 0) && icons.ActualHeight > 20,
                p + "Action icons › When you point at a row hides the icons of the other cards; their line keeps its place");

            // Drive the real card's pointer handlers without moving the user's mouse. Use a card away from the cursor.
            static void Pointer(UIElement target, RoutedEvent signal) =>
                target.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = signal });
            static bool Painted(FrameworkElement element) => element.IsVisible && element.Opacity == 1
                && Ancestors(element).OfType<UIElement>().All(e => e.Opacity == 1);
            async Task CheckHeading(CardActionSettings choice, TextBox searchBox)
            {
                string label = "Open list " + choice.Style + (choice.Above ? " above" : "") + ": ";
                var heading = Require<Panel>(view, "current-list-heading");
                var line = Require<Border>(heading, "current-list-icon-line");
                var share = Require<Button>(line, "current-list-share");
                var title = Require<Button>(heading, "edit-current-list-name");
                var count = Require<TextBlock>(heading, "current-list-count");
                var commands = Require<WrapPanel>(view, "workspace-actions");
                Pointer(heading, Mouse.MouseLeaveEvent);
                await Idle();
                double idleHeight = heading.ActualHeight, top = At(commands).Y;
                bool Compact() => line.Opacity == 0 && !share.IsHitTestVisible && Painted(count)
                    && Math.Abs(heading.ActualHeight - idleHeight) < 1.5 && Math.Abs(At(commands).Y - top) < 1.5;
                check(Compact() && idleHeight < alwaysHeadingHeight - 15, label + "no space is reserved for the hidden toolbar");
                Pointer(heading, Mouse.MouseEnterEvent);
                await Idle();
                bool expand = choice.Style == CardActionSettings.Expanding;
                bool swap = choice.Style == CardActionSettings.ReplaceLabels;
                check(Painted(title) && Painted(share) && share.IsHitTestVisible && Painted(count) != swap
                    && Math.Abs(At(line).X - At(title).X) < 4
                    && (swap ? SameLine(line, count) && At(line).Y + line.ActualHeight < top
                        : choice.Above ? Under(title, line) : Under(line, count))
                    && (expand ? At(commands).Y > top + 15 : Math.Abs(At(commands).Y - top) < 1.5),
                    label + $"hover uses the chosen placement and keeps the title visible [title {At(title).Y:0}, counts {At(count).Y:0}, toolbar {At(line).Y:0}, commands {top:0} → {At(commands).Y:0}]");
                var centre = share.TranslatePoint(new Point(share.ActualWidth / 2, share.ActualHeight / 2), main);
                var hit = main.InputHitTest(centre);
                check(hit == share || hit is Visual visual && Ancestors(visual).Contains(share),
                    label + $"Share receives pointer input [hit {hit?.GetType().Name}]");
                Pointer(heading, Mouse.MouseLeaveEvent);
                await Idle();
                check(Compact(), label + "leaving restores the counts and compact header");
                title.Focus();
                await Idle();
                check(title.IsKeyboardFocused && Painted(share) && share.IsTabStop, label + "keyboard focus reveals the toolbar");
                share.Focus();
                await Idle();
                check(share.IsKeyboardFocused && Painted(share), label + "tabbing into the toolbar keeps it visible");
                searchBox.Focus();
                await Idle();
                check(Compact(), label + "moving focus away hides the toolbar");
            }
            foreach (var option in new[]
            {
                instant, instant with { Above = true }, instant with { Style = CardActionSettings.Expanding },
                instant with { Style = CardActionSettings.ReplaceLabels },
            })
            {
                state.UpdateSettingsQuiet(s => s with { CardActions = option });
                await Use(CardLayouts.Rows);
                Click(Require<Button>(view, $"open-task-list-{list.Id}"));
                await Idle();
                var search = Require<TextBox>(view, "workspace-search");
                search.Focus();
                await Idle();
                await CheckHeading(option, search);
                long id = Require<Border>(view, $"task-card-{later.Id}").IsMouseOver ? overdue.Id : later.Id;
                string mode = "#100 " + option.Style + (option.Above ? " above" : "") + ": ";
                var idle = Require<Border>(view, $"task-card-{id}");
                double height = idle.ActualHeight;
                check(height < alwaysHeight - 15 && Require<Border>(idle, $"task-icon-line-{id}") is { Opacity: 0, IsHitTestVisible: false },
                    mode + $"the idle card has no reserved space for actions [idle {height:0}, always {alwaysHeight:0}]");
                Tick(Require<CheckBox>(idle, $"select-task-{id}"));
                await Idle();
                search.Focus();
                await Idle();
                var selected = Require<Border>(view, $"task-card-{id}");
                selected.BringIntoView();
                await Idle();
                // BringIntoView only guarantees the card is visible. Give the requested popup side
                // room as well, even on a small runner desktop. Test edge avoidance separately.
                var scroll = Ancestors(selected).OfType<ScrollViewer>().First();
                var viewport = Ancestors(selected).OfType<ScrollContentPresenter>().First();
                double rowTop = scroll.VerticalOffset + selected.TranslatePoint(new Point(), viewport).Y;
                scroll.ScrollToVerticalOffset(rowTop - (viewport.ActualHeight - height) / 2);
                await Idle();
                var line = Require<Border>(selected, $"task-icon-line-{id}");
                var select = Require<CheckBox>(selected, $"select-task-{id}");
                var label = Require<TextBlock>(selected, $"task-added-{id}");
                var name = Require<Button>(selected, $"edit-task-{id}");
                var action = Require<Button>(selected, $"task-done-{id}");
                bool Resting() => line.Opacity == 0 && !line.IsHitTestVisible && Painted(label)
                    && Math.Abs(selected.ActualHeight - height) < 1.5;
                check(ItemsView.Picked.Contains(id) && Resting(), mode + "selection alone leaves the icons hidden");
                Pointer(selected, Mouse.MouseEnterEvent);
                await Idle();
                bool expands = option.Style == CardActionSettings.Expanding;
                bool replace = option.Style == CardActionSettings.ReplaceLabels;
                check(Painted(action) && action.IsHitTestVisible && Painted(name) && Painted(label) != replace
                    && (expands ? selected.ActualHeight > height + 15 : Math.Abs(selected.ActualHeight - height) < 1.5),
                    mode + $"hover shows actions with the expected labels and card height [before {height:0}, after {selected.ActualHeight:0}]");
                if (option.Style == CardActionSettings.Floating)
                {
                    check(option.Above ? Under(name, line) : Under(line, name), mode + "the floating bar follows the chosen placement");
                    var centre = action.TranslatePoint(new Point(action.ActualWidth / 2, action.ActualHeight / 2), main);
                    var relative = main.TranslatePoint(centre, selected);
                    var hit = main.InputHitTest(centre);
                    check((relative.Y < 0 || relative.Y > selected.ActualHeight)
                        && (hit == action || hit is Visual visual && Ancestors(visual).Contains(action)),
                        mode + "Done receives pointer input outside the card, over adjacent rows"
                        + $" [centre {centre.X:0},{centre.Y:0}, relative Y {relative.Y:0}, hit {hit?.GetType().Name}]");
                }
                if (replace) check(SameLine(action, label), mode + "icons occupy the label row");
                Pointer(selected, Mouse.MouseLeaveEvent);
                await Idle();
                check(Resting(), mode + "leaving the card restores the compact layout and labels");
                name.Focus();
                await Idle();
                check(selected.IsKeyboardFocusWithin && Painted(action) && action.IsHitTestVisible && action.IsTabStop,
                    mode + "keyboard focus shows the same actions and enables tab navigation");
                action.Focus();
                await Idle();
                check(action.IsKeyboardFocused && Painted(action), mode + "moving focus to Done keeps the actions open");
                search.Focus();
                await Idle();
                check(Resting(), mode + "moving focus away hides the actions");
                if (option.Style == CardActionSettings.Floating && option.Above)
                {
                    // At the very top there is no room above. A hidden button outside the viewport
                    // must never count as a successful popup.
                    scroll.MaxHeight = 120;
                    await Idle();
                    scroll.ScrollToVerticalOffset(rowTop);
                    await Idle();
                    Pointer(selected, Mouse.MouseEnterEvent);
                    await Idle();
                    var barTop = line.TranslatePoint(new Point(), viewport).Y;
                    check(Under(line, name) && barTop >= 0 && barTop + line.ActualHeight <= viewport.ActualHeight + 1,
                        mode + $"the bar flips below at the top edge [top {barTop:0}, height {line.ActualHeight:0}, viewport {viewport.ActualHeight:0}]");
                    Pointer(selected, Mouse.MouseLeaveEvent);
                    scroll.ClearValue(FrameworkElement.MaxHeightProperty);
                    await Idle();
                }
                if (option == instant)
                {
                    select.Focus();
                    await Idle();
                    check(select.IsKeyboardFocused && select.Template.FindName("FocusRing", select) is System.Windows.Shapes.Ellipse
                            { Width: 30, Height: 30, IsVisible: true } && Painted(action),
                        "#99: a round focus ring identifies the selected checkbox and its actions remain reachable");
                }
                ItemsView.ClearPicked();
            }
            // Exercise the delayed path as well as the instant mode above, including a cancelled hover.
            state.UpdateSettingsQuiet(s => s with { CardActions = new() { FadeInMs = 100, FadeOutMs = 100 } });
            await Use(CardLayouts.Rows);
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            Require<TextBox>(view, "workspace-search").Focus();
            await Idle();
            var delayed = new[] { later.Id, overdue.Id }.Select(id => Require<Border>(view, $"task-card-{id}")).First(card => !card.IsMouseOver);
            var delayedBar = Descendants(delayed).OfType<Border>().Single(b => AutomationProperties.GetAutomationId(b).StartsWith("task-icon-line-"));
            var delayedHeading = Require<Panel>(view, "current-list-heading");
            var headerBar = Require<Border>(delayedHeading, "current-list-icon-line");
            Pointer(delayed, Mouse.MouseEnterEvent);
            Pointer(delayed, Mouse.MouseLeaveEvent);
            Pointer(delayedHeading, Mouse.MouseEnterEvent);
            Pointer(delayedHeading, Mouse.MouseLeaveEvent);
            await Task.Delay(350);
            check(delayedBar is { Opacity: 0, IsHitTestVisible: false }, "#100: crossing a card briefly cancels its pending popup");
            Pointer(delayed, Mouse.MouseEnterEvent);
            Pointer(delayedHeading, Mouse.MouseEnterEvent);
            check(headerBar.Opacity == 0, "Open list: a brief hover cancels and a new entry observes the show delay");
            check(delayedBar.Opacity == 0, "#100: pointer entry observes the configured wait");
            await Task.Delay(450);
            check(headerBar is { Opacity: 1, IsHitTestVisible: true }, "Open list: the toolbar appears after the delay and fade");
            check(delayedBar is { Opacity: 1, IsHitTestVisible: true }, "#100: the popup opens after the delay and fade");
            Pointer(delayed, Mouse.MouseLeaveEvent);
            Pointer(delayedHeading, Mouse.MouseLeaveEvent);
            check(headerBar.Opacity == 1, "Open list: the toolbar stays visible during the hide delay");
            check(delayedBar.Opacity == 1, "#100: the popup stays visible during the hide delay");
            Pointer(delayed, Mouse.MouseEnterEvent);
            await Task.Delay(600);
            check(headerBar is { Opacity: 0, IsHitTestVisible: false }, "Open list: the toolbar fades out and releases pointer input");
            check(delayedBar is { Opacity: 1, IsHitTestVisible: true }, "#100: re-entering during the hide delay cancels the pending dismissal");
            Pointer(delayed, Mouse.MouseLeaveEvent);
            await Task.Delay(600);
            check(delayedBar is { Opacity: 0, IsHitTestVisible: false }, "#100: the popup fades out and stops intercepting clicks");
            state.UpdateSettingsQuiet(s => s with { ActionIcons = ActionIconModes.Always, CardActions = new() });

            // ── B · Tiles ──
            p = "R9 B: ";
            await Use(CardLayouts.Tiles);
            var tile = Require<Border>(view, ListCardId(list.Id));
            var row = VisualTreeHelper.GetParent(tile) as WrapPanel;
            check(tile.Width == 560 && row != null, p + "a list is a tile in a wrapping row");
            var pendingTile = Require<Border>(view, ListCardId(pendingId));
            var looseTile = Require<Border>(view, ListCardId(TaskLists.UngroupedId));
            bool two = VisualTreeHelper.GetParent(pendingTile) is WrapPanel first2 && first2.ActualWidth >= 2 * (560 + 12);
            check(two ? Math.Abs(At(pendingTile).Y - At(looseTile).Y) < 1.5 && At(looseTile).X > At(pendingTile).X + 500
                    : At(looseTile).Y > At(pendingTile).Y + 40 && Math.Abs(At(looseTile).X - At(pendingTile).X) < 1.5,
                p + "tiles sit side by side when the page is wide enough for two, and one under the other when it is not");
            var ring = Find<Grid>(view, $"task-list-progress-{list.Id}");
            listName = Require<Button>(view, $"edit-task-list-{list.Id}");
            activeTag = Require<TextBlock>(view, $"task-list-active-{list.Id}");
            check(ring != null && Descendants(ring!).OfType<TextBlock>().Any(t => t.Text == "25%") && At(ring!).X < At(listName).X
                && At(activeTag).X > At(listName).X && SameLine(listName, activeTag) && activeTag.Text == "3 active",
                p + "the tile starts with the progress ring (25%), then one line: name, active, done");
            icons = Require<Panel>(view, $"task-list-icons-{list.Id}");
            check(Under(icons, listName) && Math.Abs(At(icons).X - At(listName).X) < 4 && Inside(icons, tile)
                && Find<StackPanel>(view, $"task-list-next-{list.Id}") == null,
                p + "the action icons are on the line below, left aligned under the name; the tile has no other lines");
            if (Find<Border>(view, ListCardId(inner.Id)) == null) { Click(Require<Button>(view, $"task-list-toggle-{list.Id}")); await Idle(); }
            check(Find<Border>(view, ListCardId(inner.Id)) != null && Find<TextBlock>(view, $"task-list-path-{inner.Id}")?.Text.Contains(list.Name) == true
                && Find<Button>(view, $"task-list-toggle-{list.Id}") is { } toggle && Under(toggle, Require<Button>(view, $"edit-task-list-{list.Id}")),
                p + "a list inside another list is a tile that says where it is, shown and hidden from its parent's icon line");
            check(new[] { pendingId, TaskLists.UngroupedId, list.Id, inner.Id, weekly.Id }.All(id => LineFits(ListCardId(id), $"task-list-more-{id}")),
                p + "a tile's line never wraps: tags that do not fit fold into +n");
            // The smallest window: a list tile is as wide as the page and its icons and "lists inside" button stay in it.
            double listWindow = main.Width;
            main.Width = main.MinWidth;
            await Idle();
            view = (ItemsView)main.Page.Content;
            var slimTile = Find<Border>(view, ListCardId(list.Id));
            var slimRow = slimTile == null ? null : VisualTreeHelper.GetParent(slimTile) as WrapPanel;
            var slimParts = (Find<Panel>(view, $"task-list-icons-{list.Id}")?.Children.OfType<FrameworkElement>() ?? Enumerable.Empty<FrameworkElement>())
                .Append(Find<Button>(view, $"task-list-toggle-{list.Id}")).ToList();
            bool slimFits = slimTile != null && slimRow != null && Inside(slimTile, slimRow) && slimParts.Count > 1
                && slimParts.All(part => part is { IsVisible: true } && Inside(part, slimTile)) && LineFits(ListCardId(list.Id), $"task-list-more-{list.Id}");
            check(slimFits, p + "in the smallest window a list tile is as wide as the page, with its icons and its lists-inside button in it" + (slimFits ? "" :
                $" [row {Math.Round(slimRow?.ActualWidth ?? -1)}; tile {Math.Round(slimTile?.ActualWidth ?? -1)}; parts end at "
                + string.Join(", ", slimParts.Select(part => part == null || slimTile == null ? "none" : Math.Round(part.TranslatePoint(new Point(part.ActualWidth, 0), slimTile).X).ToString()))
                + $"; {fitNote}]"));
            main.Width = listWindow;
            await Idle();
            view = (ItemsView)main.Page.Content;
            capture(main, "r9-b-lists");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            var taskTile = Require<Border>(view, $"task-card-{plain.Id}");
            plainAdded = Find<TextBlock>(view, $"task-added-{plain.Id}");
            plainName = Require<Button>(view, $"edit-task-{plain.Id}");
            check(view.CurrentLocation.ListId == list.Id && taskTile.Width == 560 && VisualTreeHelper.GetParent(taskTile) is WrapPanel,
                p + "inside a list every task is a card in a wrapping row");
            var tileActions = Require<Panel>(view, $"task-row-actions-{plain.Id}");
            check(plainAdded != null && SameLine(plainName, plainAdded) && Under(tileActions, plainName) && Inside(tileActions, taskTile)
                && Find<CheckBox>(view, $"select-task-{plain.Id}") != null,
                p + "the task card has the box, one line with the name and the day added, and the icons on the line below");
            var busyTile = Require<Border>(view, $"task-card-{later.Id}");
            check(Inside(Require<Panel>(view, $"task-row-actions-{later.Id}"), busyTile) && TaskFits(later.Id)
                && TaskFits(overdue.Id) && Find<Border>(view, "deck-select-bar") != null,
                p + "a dated task's line and icons fit inside the card, under the select line");
            // The smallest window is narrower than a tile: the tile takes the width of the page instead of being cut off.
            double tileWindow = main.Width;
            main.Width = main.MinWidth;
            await Idle();
            view = (ItemsView)main.Page.Content;
            var smallTile = Find<Border>(view, $"task-card-{later.Id}");
            var smallRow = smallTile == null ? null : VisualTreeHelper.GetParent(smallTile) as WrapPanel;
            bool tileFits = smallTile != null && smallRow != null && Inside(smallTile, smallRow)
                && Find<Panel>(view, $"task-row-actions-{later.Id}") is { } smallIcons && Inside(smallIcons, smallTile)
                && TaskFits(later.Id);
            check(tileFits, p + "in the smallest window a tile is as wide as the page, with its line and icons inside it" + (tileFits ? "" :
                $" [window {Math.Round(main.ActualWidth)}; row {Math.Round(smallRow?.ActualWidth ?? -1)}; tile {Math.Round(smallTile?.ActualWidth ?? -1)}; {fitNote}]"));
            main.Width = tileWindow;
            await Idle();
            view = (ItemsView)main.Page.Content;
            check(Find<Border>(view, $"task-card-{later.Id}") is { Width: 560 }, p + "the tile is 560 px again when the window is wide");
            capture(main, "r9-b-tasks");

            // ── C · Two panes ──
            p = "R9 C: ";
            await Use(CardLayouts.Panes);
            var pane = Find<Border>(view, "list-pane");
            check(pane is { IsVisible: true } && Find<Border>(view, "panes-choose") != null && Find<Border>(view, ListCardId(list.Id)) == null,
                p + "the Tasks page shows the list tree on the left and asks to choose a list");
            check(Find<Button>(view, $"open-task-list-{pendingId}") != null && Find<Button>(view, $"open-task-list-{TaskLists.UngroupedId}") != null
                && Find<Button>(view, $"open-task-list-{inner.Id}") is { } innerRow && innerRow.Margin.Left == 18
                && Find<Button>(view, "panes-new-list") is { HorizontalAlignment: HorizontalAlignment.Left },
                p + "the tree has Today's Pending, Un-grouped, every list with the lists inside it one step in, and New list on the left");
            check(Find<Border>(view, $"task-list-count-{list.Id}") is { } treeCount && Find<Border>(view, $"task-list-count-{inner.Id}") is { } innerCount
                && Find<Border>(view, $"task-list-count-{pendingId}") is { } pendingCount && Math.Abs(At(treeCount).X - At(innerCount).X) < 1.5
                && Math.Abs(At(treeCount).X - At(pendingCount).X) < 1.5 && Text(treeCount) == "3" && Inside(treeCount, pane!),
                p + "the active counts stand in one column right after the names, on every level");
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
            plainName = Require<Button>(view, $"edit-task-{plain.Id}");
            check(pane != null && At(paneCard).X >= pane!.ActualWidth && plainAdded != null && SameLine(plainName, plainAdded)
                && Under(Require<Panel>(view, $"task-row-actions-{plain.Id}"), plainName),
                p + "the tasks are cards on the right: one line of facts, then the icons");
            var paneBusy = Require<Border>(view, $"task-card-{later.Id}");
            check(Inside(Require<Panel>(view, $"task-row-actions-{later.Id}"), paneBusy), p + "a dated task's icons stay inside its card beside the tree");
            bool laterFits = TaskFits(later.Id);
            check(laterFits, p + "a dated task's line stays inside its card beside the tree" + Measured(laterFits));
            bool overdueFits = TaskFits(overdue.Id);
            check(overdueFits, p + "an overdue task with a note keeps its line inside its card beside the tree" + Measured(overdueFits));
            check(Find<TextBlock>(view, $"task-due-{later.Id}") is { } paneDue && Inside(paneDue, paneBusy)
                && Find<TextBlock>(view, $"task-added-{later.Id}") is { } paneAdded && Shown(paneAdded) && Inside(paneAdded, paneBusy),
                p + "the due date and the day added are still on the line of a card beside the tree");
            check(Find<Border>(view, "deck-select-bar") is { } paneBar && At(paneBar).X >= pane!.ActualWidth, p + "the select line is above the cards, beside the tree");
            check(Find<TextBlock>(view, "lists-inside-heading") == null && Find<TextBlock>(view, "lists-all-heading") != null,
                p + "the lists inside are in the tree, so they are not repeated above the tasks");
            // The smallest window: the select line goes on to a second line, so every action stays in reach.
            double wide = main.Width;
            main.Width = main.MinWidth;
            await Idle();
            view = (ItemsView)main.Page.Content;
            Tick(Require<CheckBox>(view, $"select-task-{plain.Id}"));
            await Idle();
            var narrowBar = Find<Border>(view, "deck-select-bar");
            var reach = new[] { "deck-bulk-done", "deck-bulk-today", "deck-bulk-move", "deck-bulk-delete", "deck-select-clear" }
                .Select(id => Find<Button>(view, id)).ToList();
            bool reachable = narrowBar != null && reach.All(b => b is { IsVisible: true } && Inside(b, narrowBar)
                && b.TranslatePoint(new Point(0, b.ActualHeight), narrowBar).Y <= narrowBar.ActualHeight + 0.5);
            check(reachable, p + "in the smallest window every action for a selection is inside the select line" + (reachable ? "" :
                $" [window {Math.Round(main.ActualWidth)}; line {Math.Round(narrowBar?.ActualWidth ?? -1)}×{Math.Round(narrowBar?.ActualHeight ?? -1)}; ends "
                + string.Join(", ", reach.Select(b => b == null || narrowBar == null ? "none" : Math.Round(b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), narrowBar).X) + "/"
                    + Math.Round(b.TranslatePoint(new Point(b.ActualWidth, b.ActualHeight), narrowBar).Y))) + "]"));
            // The same window: icons and labels can wrap to stay inside a narrow card.
            var narrowCard = Find<Border>(view, $"task-card-{later.Id}");
            var narrowIcons = Find<Panel>(view, $"task-row-actions-{later.Id}")?.Children.OfType<FrameworkElement>().ToList() ?? new();
            bool cardHolds = narrowCard != null && narrowIcons.Count > 0 && narrowIcons.All(icon => Inside(icon, narrowCard))
                && TaskFits(later.Id, narrowCard);
            check(cardHolds, p + "in the smallest window a task card keeps its icons, name and labels inside the card" + (cardHolds ? "" :
                $" [card {Math.Round(narrowCard?.ActualWidth ?? -1)} wide; icons end at "
                + string.Join(", ", narrowIcons.Select(icon => narrowCard == null ? "?" : Math.Round(icon.TranslatePoint(new Point(icon.ActualWidth, 0), narrowCard).X).ToString()))
                + $"; {fitNote}]"));
            main.Width = wide;
            ItemsView.ClearPicked();
            await Idle();
            view = (ItemsView)main.Page.Content;
            Tick(Require<CheckBox>(view, $"select-task-{plain.Id}"));
            await Idle();
            Click(Require<Button>(view, $"open-task-list-{weekly.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == weekly.Id && Marked(weekly.Id) && !Marked(list.Id), p + "another list opens from the tree without going back");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(ItemsView.Picked.Count == 0 && Find<CheckBox>(view, $"select-task-{plain.Id}") is { IsChecked: false },
                p + "a selection belongs to the page it was made on: it is gone after another list was opened");
            capture(main, "r9-c-tasks");
            Require<TextBox>(view, "workspace-search").Text = "R9";
            await Idle();
            check(Find<Border>(view, "list-pane") == null && Find<Border>(view, ListCardId(list.Id)) != null, p + "a search has its own page, with the lists as cards");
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
            check(board != null && column.Width == 520 && At(first).X < At(second).X && At(second).X < At(column).X
                && Math.Abs(At(first).Y - At(column).Y) < 1.5,
                p + "every list is a column: Today's Pending, Un-grouped, then the lists, side by side");
            bool InColumn(Border host, long taskId) => Descendants(host).OfType<Border>().Any(b => AutomationProperties.GetAutomationId(b) == $"task-card-{taskId}");
            T Within<T>(DependencyObject host, string id) where T : FrameworkElement =>
                Descendants(host).OfType<T>().First(e => AutomationProperties.GetAutomationId(e) == id);
            check(InColumn(column, overdue.Id) && InColumn(column, later.Id) && InColumn(column, plain.Id) && !InColumn(column, done.Id)
                && !InColumn(column, deep.Id),
                p + "a column shows its own active tasks as cards");
            var headName = Within<Button>(column, $"edit-task-list-{list.Id}");
            var headActive = Within<TextBlock>(column, $"task-list-active-{list.Id}");
            var headIcons = Within<Panel>(column, $"task-list-icons-{list.Id}");
            var headOpen = Within<Button>(column, $"open-task-list-{list.Id}");
            check(SameLine(headName, headActive) && At(headActive).X > At(headName).X && headActive.Text == "3 active"
                && Under(headIcons, headName) && Under(headOpen, headName) && At(headOpen).X > At(headIcons).X && Inside(headOpen, column)
                && Find<ProgressBar>(view, $"task-list-progress-{list.Id}") is { Value: 1, Maximum: 4 },
                p + "a column's heading is one line — name, active, done — with the icons and Open on the line below, and the progress under it");
            // Today's Pending shows its first tasks only, so the reference is looked for when it is among them.
            bool pendingShowsAll = ItemsView.ListMembers(pendingId).Count(i => !i.Done) <= CardLayouts.BoardPreview;
            check((InColumn(first, later.Id) || !pendingShowsAll) && !InColumn(first, plain.Id), p + "a task that is also in Today's Pending shows in both columns");
            check(Find<Button>(view, $"board-more-{list.Id}") is { } rest && Descendants(rest).OfType<TextBlock>().Any(t => t.Text == "1 done")
                && Find<Button>(view, $"board-add-{list.Id}") is { HorizontalAlignment: HorizontalAlignment.Left }
                && Find<TextBlock>(view, $"board-empty-{weekly.Id}")?.Text == "No tasks yet",
                p + "under the cards: what is not shown, Add task on the left, and No tasks yet for an empty list");
            var smallCard = Within<Border>(column, $"task-card-{later.Id}");
            var smallName = Within<Button>(smallCard, $"edit-task-{later.Id}");
            var smallActions = Within<Panel>(smallCard, $"task-row-actions-{later.Id}");
            var smallDue = Within<TextBlock>(smallCard, $"task-due-{later.Id}");
            check((SameLine(smallName, smallDue) && At(smallDue).X > At(smallName).X || Under(smallDue, smallName))
                && Under(smallActions, smallDue) && Inside(smallActions, smallCard) && TaskFits(later.Id, smallCard)
                && Inside(Within<TextBlock>(column, $"task-due-{overdue.Id}"), column),
                p + "in a board column the date follows the name, and the labels and icons fit inside the card");
            Tick(Within<CheckBox>(smallCard, $"select-task-{later.Id}"));
            await Idle();
            var boxes = Descendants(view).OfType<CheckBox>().Where(b => AutomationProperties.GetAutomationId(b) == $"select-task-{later.Id}").ToList();
            check(boxes.Count == (pendingShowsAll ? 2 : 1) && boxes.All(b => b.IsChecked == true) && Find<TextBlock>(view, "deck-select-text")?.Text == "1 selected"
                && Find<Border>(view, "deck-select-bar") is { } boardBar && At(boardBar).Y < At(Require<Border>(view, $"board-column-{list.Id}")).Y,
                p + "the select line is above the board; a task ticked in one column is ticked in every column it stands in");
            ItemsView.ClearPicked();
            await Idle();
            check(Find<Border>(view, $"board-column-{inner.Id}") is { } innerColumn && InColumn(innerColumn, deep.Id)
                && Find<TextBlock>(view, $"task-list-path-{inner.Id}")?.Text.Contains(list.Name) == true
                && Find<Panel>(view, $"task-list-icons-{list.Id}") != null && Find<Button>(view, $"edit-task-list-{list.Id}") != null,
                p + "a list inside another list is a column that says where it is; every column has the name to edit and the icons");
            capture(main, "r9-d-lists");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == list.Id && Find<ScrollViewer>(view, "board-deck") == null
                && double.IsNaN(Require<Border>(view, $"task-card-{plain.Id}").Width) && Find<TextBlock>(view, "lists-inside-heading") != null,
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
            foreach (var mover in Application.Current.Windows.OfType<MoveTaskWindow>().ToList()) mover.Close();
            ItemsView.ClearPicked();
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
    private static bool RoundBox(CheckBox box, bool? value)
    {
        box.ApplyTemplate();
        return box.IsChecked == value && box.ActualWidth >= 32 && box.ActualHeight >= 32
            && box.Template.FindName("RoundBox", box) is System.Windows.Shapes.Ellipse { Width: 22, Height: 22, StrokeThickness: 2 }
            && box.Template.FindName("Tick", box) is System.Windows.Shapes.Path tick && tick.IsVisible == (value == true)
            && box.Template.FindName("Dash", box) is System.Windows.Shapes.Path dash && dash.IsVisible == (value == null);
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    /// <summary>A click on a box, as the mouse makes it: the box changes, then says so.</summary>
    private static void Tick(CheckBox box)
    {
        box.IsChecked = box.IsChecked != true;
        box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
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
