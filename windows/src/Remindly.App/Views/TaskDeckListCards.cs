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
    // The deck decides what opening a card means. The tree toggle, menu and selection are separate targets.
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
        bool compact = layout == TaskCardLayouts.Compact;
        bool board = layout == TaskCardLayouts.Board;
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
        var background = gallery || board || selected ? tint : surface;
        var ink = DeckListInk(accent, tint);
        string progressText = total == 0 ? "No tasks yet" : $"{done} of {total} done";
        string summary = $"{active} active · {progressText}";
        var title = TextLook.Apply(Ui.Text(name, compact ? 14 : 15, FontWeights.SemiBold,
            colour == null ? null : ink), TextStyleRules.ListName, compact ? 14 : 15, record?.Color);
        var flags = Ui.Row();
        if (record?.Pinned == true)
        {
            var pin = WorkspaceUi.Identify(Ui.Glyph(Glyphs.Pin, 13, ink), $"task-list-pin-{id}", "Pinned");
            pin.Margin = new Thickness(5, 0, 0, 0);
            flags.Children.Add(pin);
        }
        if (selected && gallery) flags.Children.Add(Ui.Glyph(Glyphs.Check, 16, ink));
        var heading = Ui.Columns("*,Auto", title, flags);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        void Detail(string key, string text, string detailGlyph)
        {
            var symbol = Ui.Glyph(detailGlyph, 12, ink);
            symbol.Margin = new Thickness(0, 0, 5, 0);
            var label = WorkspaceUi.Identify(Ui.Sub(text), key, text);
            var row = Ui.Columns("Auto,*", symbol, label);
            row.Margin = new Thickness(0, compact ? 1 : 4, 0, 0);
            info.Children.Add(row);
        }
        if (today)
            Detail("task-list-alarm-tag", PendingAlarm.Head(state.Settings.PendingAlarm, now), Glyphs.Bell);
        if (inbox) Detail("task-list-ungrouped-tag", "Tasks added without a list", Glyphs.Folder);
        if (recursive) Detail($"task-list-recursive-{id}", TaskListCycle.Label(record!), Glyphs.Repeat);
        if (place?.Inside is { Length: > 0 } inside) Detail($"task-list-inside-{id}", inside, Glyphs.Folder);
        if (place?.Path is { Length: > 0 } path) Detail($"task-list-path-{id}", "In " + path, Glyphs.MoveToList);
        if (info.Children.Count == 0 && total > 0)
        {
            long start = Clock.StartOfDay(now), end = Clock.StartOfNextDay(now);
            int due = members.Count(t => !t.Done && t.DueAt is long date && date >= start && date < end);
            Detail($"task-list-due-{id}", due > 0 ? $"{due} due today" : "Nothing due today", Glyphs.Clock);
        }

        var badge = Ui.Pill(gallery ? $"{active} active" : active.ToString(), TextLook.Meaning(ink, Ui.Res("InkBrush"))!,
            gallery || selected || board ? surface : tint, gallery ? 14 : 12.5);
        badge.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(badge, $"{active} active");
        var count = TextLook.Apply(Ui.Sub(progressText), TextStyleRules.Tag, 12.5);
        var bar = new ProgressBar
        {
            Minimum = 0, Maximum = Math.Max(1, total), Value = done, Height = 5,
            Background = DeckListMix(surface, accent, 0.19), Foreground = ink,
            BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible,
        };
        AutomationProperties.SetName(bar, progressText);
        string glyph = today ? Glyphs.Calendar : inbox ? Glyphs.Folder : recursive ? Glyphs.Repeat : Glyphs.Tasks;
        double size = gallery ? 42 : compact ? 30 : 36;
        var image = string.IsNullOrWhiteSpace(icon) || inbox
            ? Ui.Glyph(glyph, size * 0.55, ink) : Ui.Text(TaskListIcons.Selected(icon), size * 0.52, wrap: false);
        image.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border
        {
            Child = image, Background = gallery || board || selected ? surface : tint,
            CornerRadius = new CornerRadius(size / 3), Width = size, Height = size,
            VerticalAlignment = compact ? VerticalAlignment.Center : VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 10, 0),
        };

        FrameworkElement content;
        if (gallery)
        {
            var motif = Ui.Glyph(glyph, 72, ink);
            motif.Opacity = 0.10;
            motif.HorizontalAlignment = HorizontalAlignment.Right;
            motif.VerticalAlignment = VerticalAlignment.Top;
            motif.RenderTransform = new RotateTransform(-12);
            motif.RenderTransformOrigin = new Point(0.5, 0.5);
            heading.Margin = new Thickness(0, 10, 0, 0);
            bar.Margin = new Thickness(0, 8, 0, 0);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.Margin = new Thickness(6, 0, 0, 0);
            tile.HorizontalAlignment = HorizontalAlignment.Left;
            var progress = Ui.Stack(Ui.Columns("Auto,*", badge, count), bar);
            progress.Margin = new Thickness(0, 14, 0, 0);
            WorkspaceUi.Identify(progress, $"task-list-progress-{id}", summary);
            content = new Grid { Children = { motif, Ui.Stack(tile, heading, info, progress) } };
        }
        else
        {
            bar.Margin = new Thickness(0, 0, 9, 0);
            // A star column lets the status wrap even with large text in a narrow pane.
            var progress = WorkspaceUi.Identify(total > 0 ? Ui.Columns("*,1.5*", bar, count) : Ui.Columns("*", count),
                $"task-list-progress-{id}", summary);
            if (compact)
                content = DeckListCompact(tile, heading, info, badge, progress, selected);
            else
            {
                badge.Margin = new Thickness(6, 0, 0, 0);
                progress.Margin = new Thickness(0, 6, 0, 0);
                var top = Ui.Columns("*,Auto", heading, badge);
                content = board ? Ui.Stack(Ui.Columns("Auto,*", tile, top), info, progress)
                    : Ui.Columns("Auto,*", tile, Ui.Stack(top, info, progress));
            }
        }

        var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name, content, activate);
        open.Padding = new Thickness(11, compact ? 7 : 12, gallery ? 12 : 39, compact ? 7 : 12);
        open.ToolTip = name + " · " + summary + (today ? " · References to tasks in your lists" : "");
        AutomationProperties.SetHelpText(open, (selected ? "Selected. " : "") + open.ToolTip);
        _listButtons[id] = open;

        // Build the current menu only when requested. The title opens the deck, so put Edit beside its actions.
        void ShowActions(Button owner)
        {
            var menu = ListMenu(record, id, roundForDeck: true);
            if (TaskWorkspaceRules.ListNameEditable(record, lists))
                menu.Items.Insert(0, WorkspaceUi.MenuIconAction($"edit-task-list-{id}", "Edit " + name,
                    Glyphs.Edit, "indigo", () => TaskListEditor.Edit(record!)));
            WorkspaceUi.ShowMenu(owner, menu);
        }
        Button? more = null;
        more = WorkspaceUi.Action($"task-list-menu-{id}", "Actions for " + name,
            Ui.Text("⋯", 18, FontWeights.SemiBold, Ui.Res("InkSubtleBrush")), () => ShowActions(more!));
        more.Width = more.Height = 32;
        more.Margin = new Thickness(0, compact ? 0 : 6, 4, 0);
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.VerticalAlignment = compact ? VerticalAlignment.Center : VerticalAlignment.Top;
        more.HorizontalContentAlignment = HorizontalAlignment.Center;
        more.Padding = new Thickness(0);
        open.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                e.Handled = true;
                ShowActions(open);
            }
        };
        var card = WorkspaceUi.Identify(Ui.Card(new Grid { Children = { open, more } }), $"deck-list-{id}", name);
        card.Padding = card.Margin = new Thickness(0);
        card.CornerRadius = new CornerRadius(compact ? 8 : gallery ? 15 : 12);
        card.BorderBrush = selected ? ink : gallery || board ? DeckListMix(surface, accent, 0.30) : Ui.Res("BorderBrush");
        card.BorderThickness = new Thickness(selected ? 2 : 1);
        card.Background = background;
        WorkspaceUi.WatchActionVisibility(card, more);
        if (place == null || (place.Open == null && !place.Gutter && place.Depth == 0)) return card;
        FrameworkElement lead = new Border();
        if (place.Open is bool expanded)
        {
            var arrow = WorkspaceUi.Action($"task-list-toggle-{id}", (expanded ? "Hide" : "Show") + " lists inside " + name,
                Ui.Text(expanded ? "▾" : "▸", 15), () => ToggleBranch(id));
            arrow.HorizontalContentAlignment = HorizontalAlignment.Center;
            arrow.Padding = new Thickness(0);
            lead = arrow;
        }
        lead.Width = place.Open != null || (compact && place.Gutter) ? 24 : 0;
        lead.Height = 32;
        lead.VerticalAlignment = VerticalAlignment.Center;
        var level = Ui.Columns("Auto,*", lead, card);
        if (!gallery && !board) level.Margin = new Thickness(Math.Min(place.Depth, 4) * 12, 0, 0, 0);
        return level;
    }

    private static Grid DeckListCompact(Border tile, Grid title, StackPanel details, Border count, Grid progress, bool selected)
    {
        var chevron = Ui.Text(selected ? "▾" : "▸", 14, color: Ui.Res("InkSubtleBrush"));
        chevron.Margin = new Thickness(0, 0, 9, 0);
        var row = Ui.Columns("Auto,Auto,1.4*,*,Auto,*", chevron, tile, title, details, count, progress);
        for (int i = 0; i < 3; ++i) row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool? stacked = null;
        void Update(bool stack)
        {
            if (stacked == stack) return;
            stacked = stack;
            Grid.SetColumnSpan(title, stack ? 2 : 1);
            row.ColumnDefinitions[5].Width = stack ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(details, stack ? 2 : 3);
            Grid.SetColumnSpan(details, stack ? 4 : 1);
            Grid.SetRow(details, stack ? 1 : 0);
            Grid.SetColumn(progress, stack ? 2 : 5);
            Grid.SetColumnSpan(progress, stack ? 4 : 1);
            Grid.SetRow(progress, stack ? 2 : 0);
            details.Margin = new Thickness(stack ? 0 : 10, 0, 0, 0);
            progress.Margin = new Thickness(0, stack ? 4 : 0, 0, 0);
            count.Margin = new Thickness(8, 0, stack ? 0 : 16, 0);
        }
        Update(false);
        row.SizeChanged += (_, e) => Update(e.NewSize.Width < 590);
        return row;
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
