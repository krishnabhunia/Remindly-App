using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    // The two rows scroll independently. Normal wheel gestures still reach the page's vertical viewer.
    private sealed class DeckRowViewer : ScrollViewer
    {
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Shift || ScrollableWidth <= 0) return;
            ScrollToHorizontalOffset(HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private static ScrollViewer DeckStrip(FrameworkElement row)
    {
        row.HorizontalAlignment = HorizontalAlignment.Left;
        var viewer = new DeckRowViewer
        {
            Content = row, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            PanningMode = PanningMode.HorizontalOnly, Padding = new Thickness(0),
        };
        // Only overflow needs its own keyboard stop. Keep the actual actions in the normal tab order.
        viewer.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource == viewer) viewer.Focusable = viewer.ScrollableWidth > 0;
        };
        return viewer;
    }

    private FrameworkElement DeckListCard(long id, string name, string? icon, TaskList? record,
        List<TaskList> lists, TaskList? pending, CardPlace? place, string layout, bool selected, Action activate,
        List<Item>? snapshot = null)
    {
        var members = snapshot ?? ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done), active = total - done;
        bool today = pending?.Id == id, inbox = id == TaskLists.UngroupedId;
        bool recursive = TaskListCycle.IsRecursive(record);
        bool gallery = layout == TaskCardLayouts.Gallery ||
            (layout == TaskCardLayouts.Split && AppState.Current.Settings.SplitGalleryCards);
        bool compact = layout == TaskCardLayouts.Compact, board = layout == TaskCardLayouts.Board;
        bool small = compact || board;
        var state = AppState.Current;
        long now = state.Now;
        var colour = ListBrush(record);
        var accent = colour ?? Ui.Res(today ? "BlueBrush" : inbox ? "InkSubtleBrush" :
            recursive ? "AmberBrush" : (id % 3) switch
            {
                0 => "SuccessBrush", 1 => "BlueBrush", _ => "AccentBrush",
            });
        var surface = Ui.Res("CardBrush");
        var tint = DeckListMix(surface, accent, gallery ? 0.13 : 0.085);
        bool tinted = gallery || board || selected;
        var ink = DeckListInk(accent, tint);
        string progressText = total == 0 ? "No tasks yet" : $"{done}/{total} done";
        string summary = total == 0 ? progressText : $"{active} active · {progressText}";
        string glyph = today ? Glyphs.Calendar : inbox ? Glyphs.Folder : recursive ? Glyphs.Repeat : Glyphs.Tasks;
        double size = compact ? 24 : gallery ? 32 : 28;
        var image = string.IsNullOrWhiteSpace(icon) || inbox
            ? Ui.Glyph(glyph, size * 0.55, ink) : Ui.Text(TaskListIcons.Selected(icon), size * 0.52, wrap: false);
        image.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border
        {
            Child = image, Background = tinted ? surface : tint, CornerRadius = new CornerRadius(size / 3),
            Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };

        // Keep an aligned title slot for typical names. Unusually long names can extend it without losing text.
        var title = TextLook.Apply(Ui.Text(name.ReplaceLineEndings(" "), compact ? 14 : 15, FontWeights.SemiBold,
            colour == null ? null : ink, wrap: false), TextStyleRules.ListName, compact ? 14 : 15, record?.Color);
        var subject = Ui.Row(title);
        subject.MinWidth = layout == TaskCardLayouts.Split ? 126 : 146;
        if (record?.Pinned == true)
        {
            var pin = WorkspaceUi.Identify(Ui.Glyph(Glyphs.Pin, 13, ink), $"task-list-pin-{id}", "Pinned");
            pin.Margin = new Thickness(5, 0, 0, 0);
            subject.Children.Add(pin);
        }
        var data = WorkspaceUi.Identify(Ui.Row(tile, subject), $"deck-list-data-{id}", name + " · " + summary);
        data.Cursor = Cursors.Hand;
        data.Background = Brushes.Transparent;
        data.ToolTip = name + " · " + summary + (today ? " · References to tasks in your lists" : "");
        data.MouseLeftButtonUp += (_, e) => { e.Handled = true; activate(); };

        var badge = Ui.Pill(total > 0 ? $"{active} active" : progressText,
            TextLook.Meaning(ink, Ui.Res("InkBrush"))!, tinted ? surface : tint, 12);
        badge.Margin = new Thickness(8, 0, 0, 0);
        var progress = WorkspaceUi.Identify(Ui.Row(badge), $"task-list-progress-{id}", summary);
        if (total > 0)
        {
            var bar = new ProgressBar
            {
                Minimum = 0, Maximum = total, Value = done, Height = 5, Width = compact ? 64 : 36,
                Background = DeckListMix(surface, accent, 0.19), Foreground = ink,
                BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 6, 0),
            };
            AutomationProperties.SetName(bar, progressText);
            var count = TextLook.Apply(Ui.Sub(progressText), TextStyleRules.Tag, 12.5);
            count.TextWrapping = TextWrapping.NoWrap;
            progress.Children.Add(bar);
            progress.Children.Add(count);
        }
        data.Children.Add(progress);

        void Detail(string key, string text, string detailGlyph)
        {
            var symbol = Ui.Glyph(detailGlyph, 13, ink);
            symbol.Margin = new Thickness(11, 0, 5, 0);
            var label = WorkspaceUi.Identify(Ui.Sub(text.ReplaceLineEndings(" ")), key, text);
            label.TextWrapping = TextWrapping.NoWrap;
            data.Children.Add(symbol);
            data.Children.Add(label);
        }
        if (today) Detail("task-list-alarm-tag", PendingAlarm.Head(state.Settings.PendingAlarm, now), Glyphs.Bell);
        if (inbox) Detail("task-list-ungrouped-tag", "Tasks without a list", Glyphs.Folder);
        if (recursive) Detail($"task-list-recursive-{id}", TaskListCycle.Label(record!), Glyphs.Repeat);
        if (place?.Inside is { Length: > 0 } inside) Detail($"task-list-inside-{id}", inside, Glyphs.Folder);
        if (place?.Path is { Length: > 0 } path) Detail($"task-list-path-{id}", "In " + path, Glyphs.MoveToList);
        if (!today && total > 0)
        {
            long start = Clock.StartOfDay(now), end = Clock.StartOfNextDay(now);
            int due = members.Count(t => !t.Done && t.DueAt is long date && date >= start && date < end);
            if (due > 0) Detail($"task-list-due-{id}", $"{due} due today", Glyphs.Clock);
        }

        // Use the existing command definitions and the same privacy checks for both pointer and keyboard users.
        // Snapshot membership is already indexed for this refresh. Re-read on action, not once per card.
        var menu = ListMenu(record, id, roundForDeck: true, deckHasTasks: TaskShare.Shareable(members).Count > 0);
        if (TaskWorkspaceRules.ListNameEditable(record, lists))
            menu.Items.Insert(0, WorkspaceUi.MenuIconAction($"edit-task-list-{id}", "Edit " + name,
                Glyphs.Edit, "indigo", () => TaskListEditor.Edit(record!)));
        var actions = WorkspaceUi.InlineIcons($"deck-list-actions-{id}", "Actions for " + name, menu,
            action => action.StartsWith("edit-task-list-", StringComparison.Ordinal) ? action : $"{action}-{id}");
        bool collapse = compact && selected;
        var open = WorkspaceUi.RowIcon($"open-task-list-{id}", (collapse ? "Collapse " : "Open list ") + name,
            collapse ? "\uE70D" : Glyphs.ChevronRight, activate, "indigo", round: true);
        AutomationProperties.SetHelpText(open, (selected ? "Selected. " : "") + data.ToolTip);
        _listButtons[id] = open;
        var add = WorkspaceUi.RowIcon($"deck-add-{id}", "Add a task to " + name, Glyphs.Add,
            () => ItemEditor.New(Tab.TASKS, listId: id), "green", round: true);
        actions.Children.Insert(0, open);
        actions.Children.Insert(1, add);
        if (place?.Open is bool expanded)
            actions.Children.Insert(2, WorkspaceUi.RowIcon($"task-list-toggle-{id}", (expanded ? "Hide" : "Show") + " lists inside " + name,
                expanded ? "\uE70D" : Glyphs.Folder, () => ToggleBranch(id), "blue", round: true));
        foreach (var button in actions.Children.OfType<Button>())
            StyleDeckAction(button, small, button == open, button == open ? (collapse ? "Collapse" : "Open") : button == add ? "Add task" : null);

        open.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                e.Handled = true;
                WorkspaceUi.ShowMenu(open, menu);
            }
        };

        var actionRow = new Border
        {
            BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, compact ? 3 : 6, 0, 0), Margin = new Thickness(0, compact ? 4 : 7, 0, 0),
            Child = DeckStrip(actions),
        };
        var card = WorkspaceUi.Identify(Ui.Card(Ui.Stack(DeckStrip(data), actionRow)), $"deck-list-{id}", name);
        card.Padding = new Thickness(10, compact ? 5 : 9, 10, compact ? 5 : 7);
        card.Margin = new Thickness(!gallery && !board && place != null ? Math.Min(place.Depth, 4) * 12 : 0, 0, 0, 0);
        card.CornerRadius = new CornerRadius(compact ? 8 : gallery ? 15 : 12);
        card.BorderBrush = selected ? ink : gallery || board ? DeckListMix(surface, accent, 0.30) : Ui.Res("BorderBrush");
        card.BorderThickness = new Thickness(1);
        card.Background = tinted ? tint : surface;
        return card;
    }

    private static SolidColorBrush DeckListMix(Brush ground, Brush accent, double amount)
    {
        var a = ((SolidColorBrush)ground).Color;
        var b = ((SolidColorBrush)accent).Color;
        byte Mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
        var result = new SolidColorBrush(Color.FromRgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B)));
        result.Freeze();
        return result;
    }

    // A custom list colour can be nearly white or black. Keep its tint and adjust the foreground only.
    private static Brush DeckListInk(Brush accent, Brush tint)
    {
        static double Luminance(Brush brush)
        {
            var c = ((SolidColorBrush)brush).Color;
            return 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB;
        }
        var ink = Ui.Res("InkBrush");
        double bg = Luminance(tint) + 0.05;
        for (int i = 0; i < 5; i++)
        {
            var candidate = i == 0 ? accent : DeckListMix(accent, ink, i * 0.2);
            double fg = Luminance(candidate) + 0.05;
            if (Math.Max(fg, bg) / Math.Min(fg, bg) >= 4.5) return candidate;
        }
        return ink;
    }
}
