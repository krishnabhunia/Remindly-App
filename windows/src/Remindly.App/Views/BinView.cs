using System.Windows;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// The Bin's buttons and rows (round 3, step 5): deleted task lists with their tasks, single tasks, Learn and Buy
/// items and call-backs, each with Restore and Delete forever beside its name. Used by the Bin page of design A and
/// by Settings → Bin in designs B, C and D, so both show the same records.
/// </summary>
public sealed class BinPanel : StackPanel
{
    private const int MaxRows = 200;
    private readonly bool _page;
    private readonly string _group = "binFilter" + Guid.NewGuid().ToString("N");
    private string _filter = TaskBin.All;

    /// <summary>Where the page shows a message and its Undo: directly under the buttons.</summary>
    public ContentControl Messages { get; } = new()
    { Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };

    public BinPanel(bool page) => _page = page;

    private static MainWindow Main => App.Current.Main;

    public void Rebuild()
    {
        var state = AppState.Current;
        var lists = state.BinLists;
        var items = state.BinItems;
        var calls = state.BinCalls;
        int total = lists.Count + items.Count + calls.Count;
        long now = state.Now;
        (Messages.Parent as Panel)?.Children.Remove(Messages);
        Children.Clear();
        Messages.HorizontalAlignment = _page ? WorkspaceUi.Side : HorizontalAlignment.Left;   // step 6: Buttons side

        var restoreAll = WorkspaceUi.Identify(Ui.Btn("Restore all", () =>
        {
            var back = state.RestoreBin(state.BinLists, state.BinItems, state.BinCalls);
            if (!back.Empty) Main.Snack("Restored everything from the Bin", () => Undo(back));
        }), "bin-restore-all", "Restore all");
        var empty = WorkspaceUi.Identify(Ui.Btn("Empty Bin…", () =>
        {
            if (!Ui.Confirm("Delete everything in the Bin for good? This cannot be undone.")) return;
            state.EmptyBin();
            Main.Snack("Bin emptied");
        }, style: "Danger"), "bin-empty", "Empty Bin");
        restoreAll.IsEnabled = empty.IsEnabled = total > 0;
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = _page ? WorkspaceUi.Side : HorizontalAlignment.Left };
        foreach (var b in new FrameworkElement[] { restoreAll, empty }) { b.Margin = new Thickness(0, 0, 10, 6); bar.Children.Add(b); }
        bool other = items.Any(i => i.Tab != Tab.TASKS) || calls.Count > 0;
        if (_filter == TaskBin.Other && !other) _filter = TaskBin.All;
        foreach (var (code, label) in TaskBin.Filters)
        {
            if (code == TaskBin.Other && !other) continue;
            var chip = WorkspaceUi.Segment("bin-filter-" + code.ToLowerInvariant(), label, _group, () => { });
            chip.IsChecked = code == _filter;
            chip.Checked += (_, _) => { if (_filter != code) { _filter = code; Rebuild(); } };
            chip.Margin = new Thickness(0, 0, 10, 6);
            bar.Children.Add(chip);
        }
        Children.Add(WorkspaceUi.Identify(bar, "bin-actions", "Bin actions"));
        if (_page) Children.Add(Messages);

        // Each row is built only when it is going to be shown: a long deletion history costs nothing beyond the limit.
        var rows = new List<Func<Border>>();
        if (TaskBin.Shows(_filter, TaskBin.Lists))
            foreach (var list in lists)
            {
                var l = list;
                // 2.43: the lists that went to the Bin inside this one, and all their tasks, are part of this row.
                int inside = state.BinTasksInside(l).Count, listsInside = state.BinListsInside(l).Count;
                string words = TaskBin.InsideWords(listsInside, inside);
                rows.Add(() => Row("list", l.Id, Glyphs.Tasks, l.Name, TaskBin.ListKind(listsInside, inside), "Task list", l.DeletedAt!.Value, now,
                    () =>
                    {
                        var back = state.RestoreBin(new[] { l }, Array.Empty<Item>(), Array.Empty<CallReminder>());
                        if (back.Empty) return;
                        var name = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(x => x.Id == l.Id)?.Name ?? l.Name;
                        Main.Snack(words.Length == 0 ? $"Restored \"{name}\"" : $"Restored \"{name}\" with {words}",
                            () => Undo(back));
                    },
                    () =>
                    {
                        if (!Ui.Confirm(words.Length == 0 ? $"Delete the list \"{l.Name}\" for good? This cannot be undone."
                                : $"Delete the list \"{l.Name}\" and its {words} for good? This cannot be undone.")) return;
                        state.DeleteTaskListForever(l.Id);
                    }));
            }
        foreach (var item in items)
        {
            var i = item;
            if (!TaskBin.Shows(_filter, i.Tab == Tab.TASKS ? TaskBin.Tasks : TaskBin.Other)) continue;
            rows.Add(() => Row("item", i.Id, i.Tab switch { Tab.LEARN => Glyphs.Learn, Tab.SHOP => Glyphs.Cart, _ => Glyphs.Check },
                i.Title, TaskBin.ItemKind(i.Tab), From(i, state), i.DeletedAt!.Value, now,
                () =>
                {
                    var back = state.RestoreBin(Array.Empty<TaskList>(), new[] { i }, Array.Empty<CallReminder>());
                    if (!back.Empty) Main.Snack($"Restored \"{i.Title}\"", () => Undo(back));
                },
                () => { if (Ui.Confirm($"Delete \"{i.Title}\" for good? This cannot be undone.")) state.DeleteForever(i); }));
        }
        if (TaskBin.Shows(_filter, TaskBin.Other))
            foreach (var call in calls)
            {
                var c = call;
                rows.Add(() => Row("call", c.Id, Glyphs.Phone, c.Display, "Call-back", "Calls", c.DeletedAt!.Value, now,
                    () =>
                    {
                        var back = state.RestoreBin(Array.Empty<TaskList>(), Array.Empty<Item>(), new[] { c });
                        if (!back.Empty) Main.Snack($"Restored the call-back for {c.Display}", () => Undo(back));
                    },
                    () => { if (Ui.Confirm($"Delete the call-back for {c.Display} for good? This cannot be undone.")) state.DeleteCallForever(c); }));
            }
        foreach (var row in rows.Take(MaxRows)) Children.Add(row());
        if (rows.Count > MaxRows) Children.Add(Ui.Sub($"…and {rows.Count - MaxRows} more. Restore or delete some to see the rest."));
        if (rows.Count == 0)
            Children.Add(WorkspaceUi.Identify(total == 0
                ? Ui.EmptyState("The Bin is empty", "Deleted lists and tasks appear here for 30 days.")
                : Ui.EmptyState("Nothing of this kind in the Bin", "Choose All to see everything."), "bin-empty-state", "Bin is empty"));
    }

    /// <summary>Undo of a Restore. A record that changed again meanwhile is not touched, and the message says so.</summary>
    private static void Undo(AppState.BinRestore back)
    {
        int skipped = AppState.Current.ReturnToBin(back);
        if (skipped > 0) Main.Snack(skipped == 1 ? "One record changed again; Undo left it as it is."
            : $"{skipped} records changed again; Undo left them as they are.");
    }

    private static string From(Item item, AppState state)
    {
        if (item.Tab == Tab.LEARN) return "Learn";
        if (item.Tab == Tab.SHOP) return string.IsNullOrWhiteSpace(item.Group) ? "Buy" : "Buy · " + item.Group;
        var list = item.ListId is long id ? state.Settings.TaskLists.FirstOrDefault(l => l.Id == id) : null;
        var name = list?.Name ?? item.Group;
        return string.IsNullOrWhiteSpace(name) ? "No list" : "From " + name;
    }

    /// <summary>One record: icon, name, then Restore and Delete forever right beside the name; where it came from and how long it stays below.</summary>
    private static Border Row(string kind, long id, string glyph, string name, string kindLabel, string from, long deletedAt, long now,
        Action restore, Action forever)
    {
        var title = Ui.Text(name, 14.5, FontWeights.SemiBold, wrap: false);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.MaxWidth = 420;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0, 0, 12, 4);
        var restoreButton = WorkspaceUi.Identify(Ui.Btn("Restore", restore), $"bin-restore-{kind}-{id}", "Restore " + name);
        var foreverButton = WorkspaceUi.Identify(Ui.Btn("Delete forever", forever, style: "Danger"), $"bin-forever-{kind}-{id}", "Delete " + name + " forever");
        restoreButton.Margin = new Thickness(0, 0, 8, 4);
        foreverButton.Margin = new Thickness(0, 0, 12, 4);
        restoreButton.Padding = foreverButton.Padding = new Thickness(10, 3, 10, 3);
        var pill = Ui.Pill(kindLabel, Ui.Res("InkSubtleBrush"), Ui.Res("BorderBrush"));
        pill.Margin = new Thickness(0, 0, 0, 4);
        var first = new WrapPanel();
        foreach (var e in new UIElement[] { title, restoreButton, foreverButton, pill }) first.Children.Add(e);
        int days = TaskBin.DaysLeft(deletedAt, now);
        var left = Ui.Text(TaskBin.LeftLabel(days), 12.5, TaskBin.LeavingSoon(days) ? FontWeights.SemiBold : FontWeights.Normal,
            TaskBin.LeavingSoon(days) ? Ui.Res("DangerBrush") : Ui.Res("InkSubtleBrush"), wrap: false);
        var second = new WrapPanel();
        foreach (var e in new UIElement[] { Ui.Sub(from + "  ·  "), Ui.Sub("Deleted " + Clock.FormatDate(deletedAt) + "  ·  "), left }) second.Children.Add(e);
        var icon = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Ui.Res("AccentSoftBrush"),
            Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new Viewbox { Width = 15, Height = 15, Child = Ui.Glyph(glyph, 15, Ui.Res("AccentInkBrush")) },
        };
        var card = Ui.Card(Ui.Columns("Auto,*", icon, Ui.Stack(first, second)));
        card.Padding = new Thickness(12, 9, 12, 8);
        card.Margin = new Thickness(0, 0, 0, 8);
        return WorkspaceUi.Identify(card, $"bin-row-{kind}-{id}", name);
    }
}

/// <summary>Design A: the Bin as its own page in the navigation (round 3, step 5).</summary>
public sealed class BinView : ScrollViewer, IPage, IMessageHost
{
    private readonly StackPanel _root = new() { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly BinPanel _panel = new(page: true);
    private readonly TextBlock _count = Ui.Sub("");

    public ContentControl? MessageHost => _panel.Messages;

    public BinView()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = _root;
        _count.Margin = new Thickness(0, 2, 0, 12);
        _root.Children.Add(Ui.H1("Bin"));
        _root.Children.Add(WorkspaceUi.Identify(_count, "bin-count", "Bin contents"));
        _root.Children.Add(_panel);
    }

    public void Refresh()
    {
        _count.Text = TaskBin.Subtitle(AppState.Current.BinCount);
        _panel.Rebuild();
    }
}
