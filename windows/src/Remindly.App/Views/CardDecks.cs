using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// 2.46 (round 9, approved 20 Dec 2026): the list cards and task cards of the Tasks page in four layouts, chosen in
/// Settings → Appearance → List and task cards (<see cref="CardLayouts"/>). A · Compact rows, B · Tiles,
/// C · Two panes, D · Board; Classic is the card of 2.45 in <see cref="ListCard"/> and <see cref="ItemCard"/>.
/// Every layout is built from the same parts as the Classic card — the name that opens its editor, the action
/// icons, the tick box, the Done countdown — so a rule that holds for one holds for all.
/// </summary>
public sealed partial class ItemsView
{
    private const string TileTag = "deck-tile";
    // Two panes: how far the list tree was scrolled, kept while the page is redrawn.
    private static double _paneOffset;

    /// <summary>The layout this page draws. Classic outside Tasks and outside design A.</summary>
    private string Deck => _tab == Tab.TASKS ? CardLayouts.Effective(_design, AppState.Current.Settings.CardLayout) : CardLayouts.Classic;
    private string DeckListStyle => CardLayouts.ListStyle(Deck);
    private string DeckTaskStyle => CardLayouts.TaskStyle(Deck);

    // ───────────── Shared parts ─────────────

    // Compact rows: a row narrower than this shows its tags on a second line, so they are never squeezed.
    private const double ListRowWide = 1080, TaskRowWide = 940;

    /// <summary>A row's grid gets a second line, used only while the row is narrow.</summary>
    private static void TwoLines(Grid row)
    {
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }

    /// <summary>A fixed width that grows with the text size chosen for the whole app (step 6), so words still fit.</summary>
    private static double DeckWidth(double drawn) => drawn * Math.Clamp(TextLook.Size(100) / 100, 1, 1.5);

    /// <summary>The list's own colour (its name colour), or the accent.</summary>
    private static Brush DeckInk(TaskList? record) => ListBrush(record) ?? Ui.Res("AccentInkBrush");

    /// <summary>A light tint of the list's colour, for its icon, its count and a board column's heading.</summary>
    private static Brush DeckSoft(TaskList? record)
    {
        if (ListBrush(record) is not SolidColorBrush own) return Ui.Res("AccentSoftBrush");
        var soft = new SolidColorBrush(Color.FromArgb(0x26, own.Color.R, own.Color.G, own.Color.B));
        soft.Freeze();
        return soft;
    }

    private static Border DeckIcon(string? icon, TaskList? record, double size)
    {
        var symbol = Ui.Text(TaskListIcons.Selected(icon), size * 0.5, wrap: false);
        symbol.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(8), Background = DeckSoft(record), Child = symbol,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
    }

    /// <summary>A small rounded tag. It never takes a click, so a click on it reaches the card.</summary>
    private static Border DeckChip(string text, string id, string name, Brush? ink = null, Brush? soft = null)
    {
        var chip = Ui.Tag(text, ink ?? Ui.Res("InkSubtleBrush"), soft ?? Ui.Res("SurfaceBrush"));
        chip.CornerRadius = new CornerRadius(9);
        chip.Padding = new Thickness(8, 2, 8, 2);
        chip.Margin = new Thickness(0, 2, 6, 2);
        chip.IsHitTestVisible = false;
        if (chip.Child is TextBlock label)
        {
            // In a narrow row a long tag ends in "…" and says the rest when pointed at, instead of being cut.
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.ToolTip = text;
            WorkspaceUi.Identify(label, id, name);
        }
        return chip;
    }

    /// <summary>The list's name. Click it to edit the list (round 3); a protected list's name is plain text.</summary>
    private static FrameworkElement DeckListName(long id, string name, TaskList? record, List<TaskList> lists, double size)
    {
        if (TaskWorkspaceRules.ListNameEditable(record, lists))
        {
            var edit = WorkspaceUi.Link($"edit-task-list-{id}", "Edit list " + name, name, () => TaskListEditor.Edit(record!), size,
                pencil: true, color: ListBrush(record), part: TextStyleRules.ListName, listHex: record?.Color);
            edit.ToolTip = "Click the name to edit this list";
            edit.HorizontalAlignment = HorizontalAlignment.Left;
            edit.VerticalAlignment = VerticalAlignment.Center;
            return edit;
        }
        var text = TextLook.Apply(Ui.Text(name, size, FontWeights.SemiBold, ListBrush(record)), TextStyleRules.ListName, size, record?.Color);
        text.IsHitTestVisible = false;
        return text;
    }

    private static StackPanel DeckListIcons(long id, string name, TaskList? record) =>
        WorkspaceUi.InlineIcons($"task-list-icons-{id}", "Actions for " + name, ListMenu(record, id), action => $"{action}-{id}");

    /// <summary>What the card says about the list: Recursive, Pinned, the default list and its alarm, what is inside, where it is.</summary>
    private static List<Border> DeckListChips(long id, TaskList? record, TaskList? pending, string? inside, string? path)
    {
        var chips = new List<Border>();
        if (TaskListCycle.IsRecursive(record))
            chips.Add(DeckChip("↻ Recursive · " + TaskListCycle.Label(record!), $"task-list-recursive-{id}", "Recursive list",
                Ui.Res("AccentInkBrush"), Ui.Res("AccentSoftBrush")));
        if (record?.Pinned == true)
            chips.Add(DeckChip("Pinned", $"task-list-pin-{id}", "Pinned", Ui.Res("AmberBrush"), Ui.Res("AmberSoftBrush")));
        if (record != null && pending?.Id == record.Id)
        {
            chips.Add(DeckChip("Default list · references", "task-list-default-tag", "Default list"));
            chips.Add(DeckChip("🔔 " + PendingAlarm.Head(AppState.Current.Settings.PendingAlarm, AppState.Current.Now), "task-list-alarm-tag", "Alarm"));
        }
        if (record == null && id == TaskLists.UngroupedId)
            chips.Add(DeckChip("Tasks added without a list", "task-list-ungrouped-tag", "Tasks added without a list"));
        if (!string.IsNullOrEmpty(inside)) chips.Add(DeckChip("📁 " + inside, $"task-list-inside-{id}", inside));
        if (!string.IsNullOrEmpty(path)) chips.Add(DeckChip("in " + path, $"task-list-path-{id}", "Inside " + path));
        return chips;
    }

    private static ProgressBar DeckBar(int done, int total, Brush ink) => new()
    {
        Minimum = 0, Maximum = Math.Max(1, total), Value = Math.Min(done, total), Height = 5, Foreground = ink,
        Background = Ui.Res("SurfaceBrush"), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };

    /// <summary>How many tasks of the list are still active, in the list's colour.</summary>
    private static Border DeckCount(long id, int active, TaskList? record)
    {
        var pill = Ui.Pill(active.ToString(System.Globalization.CultureInfo.InvariantCulture), DeckInk(record), DeckSoft(record), 12, FontWeights.SemiBold);
        pill.MinWidth = 30;
        pill.VerticalAlignment = VerticalAlignment.Center;
        pill.IsHitTestVisible = false;
        pill.ToolTip = active == 1 ? "1 active task" : active + " active tasks";
        if (pill.Child is TextBlock number) number.HorizontalAlignment = HorizontalAlignment.Center;
        return WorkspaceUi.Identify(pill, $"task-list-active-{id}", active + " active");
    }

    /// <summary>
    /// A card whose every free spot opens the list: the Open button fills the card and lies under its content.
    /// Only the name and the action icons take clicks themselves (round 3).
    /// </summary>
    private Border DeckOpenCard(long id, string name, FrameworkElement content, Thickness padding, double minHeight)
    {
        var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name, new Border(), () => OpenTaskList(id));
        open.ToolTip = $"Open {name} — click anywhere on the card";
        open.MinHeight = minHeight;
        content.Margin = padding;
        var layers = new Grid();
        layers.Children.Add(open);
        layers.Children.Add(content);
        var card = Ui.Card(layers);
        card.Padding = new Thickness(0);
        _listButtons[id] = open;
        return WorkspaceUi.Identify(card, $"task-list-card-{id}", name);
    }

    /// <summary>
    /// Tiles sit side by side: the run of tiles between two headings goes into one wrapping row. Other cards stay
    /// one under the other, so the page is unchanged for every other layout.
    /// </summary>
    private static StackPanel DeckGrouped(StackPanel cards)
    {
        var children = cards.Children.Cast<UIElement>().ToList();
        if (!children.Any(IsTile)) return cards;
        cards.Children.Clear();
        WrapPanel? row = null;
        foreach (var child in children)
        {
            if (!IsTile(child)) { row = null; cards.Children.Add(child); continue; }
            if (row == null) { row = new WrapPanel(); cards.Children.Add(row); }
            row.Children.Add(child);
        }
        return cards;
    }

    private static bool IsTile(UIElement element) => element is FrameworkElement { Tag: string tag } && tag == TileTag;

    // ───────────── List cards: A · Compact rows and B · Tiles ─────────────

    private FrameworkElement DeckListCard(string style, long id, string name, string? icon, TaskList? record, List<TaskList> lists,
        TaskList? pending, CardPlace? place) =>
        style == CardLayouts.Tiles ? TileListCard(id, name, icon, record, lists, pending, place)
            : RowListCard(id, name, icon, record, lists, pending, place);

    /// <summary>A: one slim row — icon, name, action icons, tags, then the counts, the progress bar and the active count.</summary>
    private FrameworkElement RowListCard(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending, CardPlace? place)
    {
        var members = ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done);
        var nameCell = DeckListName(id, name, record, lists, 15);
        nameCell.MaxWidth = 320;
        // The names share one width, so the icons of every row start in one column.
        var nameHost = new Border { Child = nameCell, MinWidth = Math.Max(110, 200 - Math.Min(place?.Depth ?? 0, 3) * 24), Margin = new Thickness(10, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        var icons = DeckListIcons(id, name, record);
        icons.Margin = new Thickness(2, 0, 8, 0);
        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var chip in DeckListChips(id, record, pending, place?.Inside, place?.Path)) chips.Children.Add(chip);
        var counts = TextLook.Apply(Ui.Sub(CardLayouts.Counts(done, total)), TextStyleRules.Tag, 12.5);
        counts.TextWrapping = TextWrapping.NoWrap;
        counts.Margin = new Thickness(8, 0, 10, 0);
        counts.IsHitTestVisible = false;
        var bar = DeckBar(done, total, DeckInk(record));
        bar.Width = 110;
        bar.Margin = new Thickness(0, 0, 10, 0);
        var progress = WorkspaceUi.Identify(Ui.Row(counts, bar), $"task-list-progress-{id}", "Progress of " + name);
        var count = DeckCount(id, total - done, record);
        // Buttons side Right (step 6): the icons leave the name and go to the right edge of the row.
        var row = WorkspaceUi.ButtonsRight
            ? Ui.Columns("Auto,Auto,*,Auto,Auto,Auto", DeckIcon(icon, record, 32), nameHost, chips, progress, count, icons)
            : Ui.Columns("Auto,Auto,Auto,*,Auto,Auto", DeckIcon(icon, record, 32), nameHost, icons, chips, progress, count);
        int chipsColumn = WorkspaceUi.ButtonsRight ? 2 : 3;
        TwoLines(row);
        var card = DeckOpenCard(id, name, row, new Thickness(10, 5, 12, 5), 44);
        card.Margin = new Thickness(0, 0, 0, 4);
        WorkspaceUi.WatchActionVisibility(card, icons);
        // In a narrow window the tags go to a second line under the name, the bar steps aside, then the counts;
        // the name, the icons and the active count always stay on the first line.
        bool? below = null;
        card.SizeChanged += (_, _) =>
        {
            bool showBar = total > 0 && card.ActualWidth >= 900, showCounts = card.ActualWidth >= 720;
            bar.Visibility = showBar ? Visibility.Visible : Visibility.Collapsed;
            counts.Visibility = showCounts ? Visibility.Visible : Visibility.Collapsed;
            // A long name wraps instead of pushing the icons and the active count out of the row. The room is worked
            // out from what this width shows (counts about 170 px, bar 120 px), not from the layout of a moment ago.
            double beside = icons.ActualWidth + (showCounts ? 170 : 0) + (showBar ? 120 : 0) + count.ActualWidth;
            nameCell.MaxWidth = Math.Clamp(card.ActualWidth - 100 - beside, 110, 320);
            bool narrow = chips.Children.Count > 0 && card.ActualWidth < ListRowWide;
            if (narrow == below) return;
            below = narrow;
            Grid.SetRow(chips, narrow ? 1 : 0);
            Grid.SetColumn(chips, narrow ? 1 : chipsColumn);
            Grid.SetColumnSpan(chips, narrow ? 5 : 1);
            chips.Margin = narrow ? new Thickness(10, 0, 0, 2) : new Thickness(0);
        };
        if (total == 0) bar.Visibility = Visibility.Collapsed;
        return Levelled(card, place, id, name, top: 6);
    }

    /// <summary>B: a tile — icon, name and counts, a progress ring, tags, the next pending tasks, the icons along the bottom.</summary>
    private FrameworkElement TileListCard(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending, CardPlace? place)
    {
        var members = ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done);
        var ink = DeckInk(record);
        var nameCell = DeckListName(id, name, record, lists, 16);
        var counts = TextLook.Apply(Ui.Sub(CardLayouts.Counts(done, total)), TextStyleRules.Tag, 12.5);
        counts.IsHitTestVisible = false;
        var words = Ui.Stack(nameCell, counts);
        words.Margin = new Thickness(10, 0, 8, 0);
        words.VerticalAlignment = VerticalAlignment.Center;
        var percent = Ui.Text(CardLayouts.Percent(done, total), 10.5, FontWeights.SemiBold, wrap: false);
        var ring = Ui.Ring(CardLayouts.Fraction(done, total), 44, ink, Ui.Res("SurfaceBrush"), percent, 5);
        ring.IsHitTestVisible = false;
        WorkspaceUi.Identify(ring, $"task-list-progress-{id}", "Progress of " + name);
        var head = Ui.Columns("Auto,*,Auto", DeckIcon(icon, record, 40), words, ring);

        var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        // A tile cannot step to the right, so a list inside another list says where it is.
        string? path = place?.Path ?? (place is { Depth: > 0 } ? TaskTree.Of(lists).InsideText(id) : null);
        foreach (var chip in DeckListChips(id, record, pending, place?.Inside, path)) chips.Children.Add(chip);
        if (place?.Open is bool isOpen)
        {
            var arrow = WorkspaceUi.Action($"task-list-toggle-{id}", (isOpen ? "Hide" : "Show") + " the lists inside " + name,
                Ui.Text(isOpen ? "▾ Hide the lists inside" : "▸ Show the lists inside", 12, FontWeights.SemiBold, Ui.Res("AccentInkBrush"), wrap: false),
                () => ToggleBranch(id));
            arrow.Padding = new Thickness(4, 2, 4, 2);
            chips.Children.Add(arrow);
        }

        // The next pending tasks, so a list does not have to be opened to see what is waiting in it.
        var next = new StackPanel { Margin = new Thickness(0, 8, 0, 0), MinHeight = 40, IsHitTestVisible = false };
        var active = members.Where(i => !i.Done).ToList();
        var (shown, more) = CardLayouts.Preview(active.Count, CardLayouts.TilePreview);
        foreach (var item in active.Take(shown))
        {
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = ink, Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var title = Ui.Text(item.Title, 12.5, color: Ui.Res("InkSubtleBrush"), wrap: false);
            next.Children.Add(Ui.Columns("Auto,*", dot, title));
        }
        if (more > 0) next.Children.Add(Ui.Sub($"+ {more} more"));
        WorkspaceUi.Identify(next, $"task-list-next-{id}", "Next pending tasks");

        var icons = DeckListIcons(id, name, record);
        icons.HorizontalAlignment = WorkspaceUi.Side;
        var foot = new Border
        {
            BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0),
            Margin = new Thickness(0, 8, 0, 0), Child = icons,
        };
        var card = DeckOpenCard(id, name, Ui.Stack(head, chips, next, foot), new Thickness(14, 12, 14, 10), 150);
        card.Width = DeckWidth(330);
        card.Margin = new Thickness(0, 0, 12, 12);
        card.VerticalAlignment = VerticalAlignment.Top;
        card.Tag = TileTag;
        WorkspaceUi.WatchActionVisibility(card, icons);
        return card;
    }

    // ───────────── Task cards ─────────────

    /// <summary>A task as the chosen layout draws it. Learn items and the other designs keep the Classic card.</summary>
    private Border TaskCardFor(Item item, long now, Button? taskBadge = null, bool asToday = false)
    {
        string style = item.Tab == Tab.TASKS ? DeckTaskStyle : CardLayouts.Classic;
        return style == CardLayouts.Classic ? ItemCard(item, now, taskBadge: taskBadge, asToday: asToday)
            : DeckTaskCard(style, item, now, taskBadge, asToday);
    }

    /// <summary>The task's date as a tag whose colour says what it means: overdue red, today amber, later blue.</summary>
    private static Border? DueChip(Item item, long now, bool asToday)
    {
        bool returns = item.Done && item.RepeatMode != "OFF";
        // Today's Pending: every card reads today's date, without a time. The stored due date is not changed (2.38).
        bool today = asToday && !returns;
        var text = today ? TaskFind.TodayLabel(now) : Ui.DueText(item.DueAt, item.DueHasTime, now);
        if (text.Length == 0 || !(today || item.Done || Parts(item).DateTime)) return null;
        var (ink, soft) = CardLayouts.DueTone(item.DueAt, item.Done, now, today) switch
        {
            CardLayouts.DueOverdue => ("DangerBrush", "DangerSoftBrush"),
            CardLayouts.DueToday => ("AmberBrush", "AmberSoftBrush"),
            CardLayouts.DueLater => ("BlueBrush", "BlueSoftBrush"),
            _ => ("InkSubtleBrush", "SurfaceBrush"),
        };
        // Coloured text off (step 6) keeps every date plain.
        return DeckChip((returns ? "Returns " : "") + text, $"task-due-{item.Id}", "Due " + text,
            TextLook.Meaning(Ui.Res(ink), Ui.Res("InkSubtleBrush")), TextLook.Meaning(Ui.Res(soft), Ui.Res("SurfaceBrush")));
    }

    /// <summary>
    /// A task in one of the new layouts. Rows: one line. Two panes: two lines. Tiles: a card of fixed width.
    /// <paramref name="mini"/>: the small card of a board column.
    /// </summary>
    private static Border DeckTaskCard(string style, Item item, long now, Button? taskBadge, bool asToday, bool mini = false)
    {
        string key = DoneFlow.Key(item);
        bool right = WorkspaceUi.ButtonsRight;
        var check = CompletionCheck(item);
        var title = TitleButton(item, mini ? 14 : 15);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.VerticalAlignment = VerticalAlignment.Center;

        // Undo and the row's actions sit together, beside the name (round 3).
        var actions = Ui.Row();
        if (DoneFlow.Strip(key) is { } strip) actions.Children.Add(strip);
        var rowActions = RowActions(item, asToday);
        actions.Children.Add(rowActions);

        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (DueChip(item, now, asToday) is { } due) chips.Children.Add(due);
        foreach (var tag in TagList(item, now, asToday))
        {
            if (tag is FrameworkElement element) element.Margin = new Thickness(0, 2, 6, 2);
            chips.Children.Add(tag);
        }
        if (taskBadge != null && !mini) { taskBadge.Margin = new Thickness(0, 0, 6, 0); chips.Children.Add(taskBadge); }
        if (!mini && !string.IsNullOrWhiteSpace(item.Notes))
        {
            var note = Ui.Sub(item.Notes.Trim().Replace('\n', ' '));
            note.TextWrapping = TextWrapping.NoWrap;
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            note.MaxWidth = style == CardLayouts.Rows ? 260 : 300;
            note.ToolTip = item.Notes.Trim();
            TextLook.Apply(note, TextStyleRules.TaskMeta, 12.5, ListHex(item));
            chips.Children.Add(WorkspaceUi.Identify(note, $"task-meta-{item.Id}", note.Text));
        }

        // "Added Tue, 08 Dec, 19:05" in green: the day the task was created, never the day it was edited.
        TextBlock? added = null;
        if (AddedText(item, now) is { Length: > 0 } addedOn)
        {
            added = TextLook.Apply(Ui.Text(addedOn, 12.5, color: TextLook.Meaning(Ui.Res("SuccessBrush"), Ui.Res("InkSubtleBrush")), wrap: false),
                TextStyleRules.TaskMeta, 12.5, ListHex(item));
            added.Margin = new Thickness(8, 0, 0, 0);
            WorkspaceUi.Identify(added, $"task-added-{item.Id}", addedOn);
        }
        UIElement Added() => (UIElement?)added ?? new Border();

        FrameworkElement body;
        Action<Border>? reflow = null;
        var padding = new Thickness(12, 8, 12, 8);
        if (mini)
        {
            // Board: tick box and name; the date and tags; the icons.
            chips.Margin = new Thickness(28, 2, 0, 0);
            if (added != null) { added.Margin = new Thickness(0, 2, 6, 2); added.FontSize = TextLook.Size(11.5); chips.Children.Add(added); }
            // The icons use the whole width of the small card: a task can have seven.
            rowActions.Margin = new Thickness(0);
            actions.Margin = new Thickness(0, 4, 0, 0);
            actions.HorizontalAlignment = WorkspaceUi.Side;
            body = Ui.Stack(Ui.Columns("Auto,*", check, title), chips, actions);
            padding = new Thickness(10, 8, 8, 6);
        }
        else if (style == CardLayouts.Tiles)
        {
            chips.Margin = new Thickness(30, 6, 0, 0);
            // The day added wraps with the tags, so the last line is free for the icons: a task can have seven,
            // and they need the whole width of the card.
            if (added != null) { added.Margin = new Thickness(0, 2, 6, 2); chips.Children.Add(added); }
            rowActions.Margin = new Thickness(0);
            actions.Margin = new Thickness(26, 8, 0, 0);
            actions.HorizontalAlignment = WorkspaceUi.Side;
            body = Ui.Stack(Ui.Columns("Auto,*", check, title), chips, actions);
            padding = new Thickness(14, 12, 14, 10);
        }
        else if (style == CardLayouts.Panes)
        {
            // The name takes the width the pane has and wraps; the icons follow it and move to the next line when
            // the name is long (as on the Classic card), so they are never pushed out of the card.
            FrameworkElement first;
            actions.Margin = new Thickness(6, 0, 0, 0);
            if (right) first = Ui.Columns("Auto,*,Auto", check, title, actions);
            else
            {
                var nameRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                nameRow.Children.Add(title);
                nameRow.Children.Add(actions);
                first = Ui.Columns("Auto,*", check, nameRow);
            }
            var second = Ui.Columns("*,Auto", chips, Added());
            second.Margin = new Thickness(30, 4, 0, 0);
            body = Ui.Stack(first, second);
        }
        else
        {
            // Rows: the names share one width, so the icons of every row start in one column.
            title.MaxWidth = 380;
            var nameHost = new Border { Child = title, MinWidth = 210, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            actions.Margin = new Thickness(0, 0, 4, 0);
            var row = right
                ? Ui.Columns("Auto,Auto,*,Auto,Auto", check, nameHost, chips, Added(), actions)
                : Ui.Columns("Auto,Auto,Auto,*,Auto", check, nameHost, actions, chips, Added());
            TwoLines(row);
            body = row;
            padding = new Thickness(12, 4, 12, 4);
            // In a narrow window the tags (and the day added) go to a second line; a task without tags stays one line.
            bool? below = null;
            reflow = card =>
            {
                bool narrow = chips.Children.Count > 0 && card.ActualWidth < TaskRowWide;
                if (narrow != below)
                {
                    below = narrow;
                    Grid.SetRow(chips, narrow ? 1 : 0);
                    Grid.SetColumn(chips, narrow ? 1 : right ? 2 : 3);
                    Grid.SetColumnSpan(chips, narrow ? (right ? 4 : 3) : 1);
                    chips.Margin = narrow ? new Thickness(2, 0, 0, 2) : new Thickness(0);
                    if (!right && added != null) Grid.SetRow(added, narrow ? 1 : 0);
                }
                // A long name wraps instead of pushing the icons and the day added out of the row.
                bool addedBeside = added != null && (right || !narrow);
                title.MaxWidth = Math.Clamp(card.ActualWidth - 70 - actions.ActualWidth - (addedBeside ? added!.ActualWidth + 8 : 0), 140, 380);
            };
        }

        var card = Ui.Card(body);
        card.Padding = padding;
        card.Margin = new Thickness(0, 0, 0, mini ? 6 : 4);
        if (!mini && style == CardLayouts.Tiles)
        {
            card.Width = DeckWidth(360);
            card.Margin = new Thickness(0, 0, 12, 12);
            card.VerticalAlignment = VerticalAlignment.Top;
            card.Tag = TileTag;
        }
        WorkspaceUi.Identify(card, $"task-card-{item.Id}", item.Title);
        WorkspaceUi.WatchActionVisibility(card, rowActions);
        if (item.Personal) card.BorderBrush = Ui.Res("AccentSoftBrush");
        if (reflow != null) card.SizeChanged += (_, _) => reflow(card);
        return DoneFlow.Track(card, key);
    }

    // ───────────── The Tasks page of C · Two panes and D · Board ─────────────

    /// <summary>The Tasks page when the layout draws it as a whole; null for the layouts that draw one card per list.</summary>
    private UIElement? DeckOverview(List<TaskList> lists, TaskList? pending) => Deck switch
    {
        CardLayouts.Panes => Ui.Scroll(WorkspaceUi.Identify(Ui.EmptyState("Choose a list",
            $"Pick a list on the left to see its tasks here. A task added from this page goes to {TaskLists.UngroupedName}."), "panes-choose", "Choose a list")),
        CardLayouts.Board => BoardDeck(lists, pending),
        _ => null,
    };

    /// <summary>
    /// The lists below "Always here", as the page's Sort and Filter put them: every level in the chosen order, each
    /// list followed by the lists inside it. A filter shows its matches on one level.
    /// </summary>
    private List<(TaskList List, int Depth)> DeckLists(List<TaskList> lists, TaskList? pending)
    {
        var tree = TaskTree.Of(lists);
        List<TaskList> Order(IEnumerable<TaskList> set) =>
            TaskFind.SortLists(set.Select(l => Stat(l, lists)), _listSort, _listReversed, pending?.Id);
        var result = new List<(TaskList, int)>();
        if (TaskFind.ListFilterCount(_listType) > 0)
        {
            foreach (var list in Order(lists.Where(l => TaskFind.ListMatches(l, _listType))))
                if (list.Id != pending?.Id) result.Add((list, 0));
            return result;
        }
        // Every level, however deep (lists inside lists can have any number). A list is taken once, so a parent
        // link that loops in damaged data cannot make the walk run for ever.
        var seen = new HashSet<long>();
        void Walk(long parent, int depth)
        {
            foreach (var list in Order(tree.Children(parent)))
            {
                if (list.Id == pending?.Id || !seen.Add(list.Id)) continue;
                result.Add((list, depth));
                Walk(list.Id, depth + 1);
            }
        }
        Walk(0, 0);
        return result;
    }

    /// <summary>Today's Pending and Un-grouped are always there; a list-type filter shows Today's Pending only when it matches.</summary>
    private (bool Pending, bool Ungrouped) DeckStanding(TaskList? pending) =>
        TaskWorkspaceRules.StandingCards(pending != null && (TaskFind.ListFilterCount(_listType) == 0 || TaskFind.ListMatches(pending, _listType)), null);

    /// <summary>C: the list tree, beside every Tasks page. The open list is marked; a click opens a list in place.</summary>
    private UIElement WithListPane(UIElement body)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // The tasks go in first, so the page's scroll position is still read from and restored to them.
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        var pane = ListPane();
        Grid.SetColumn(pane, 0);
        grid.Children.Add(pane);
        return WorkspaceUi.Identify(grid, "two-panes", "Lists and tasks");
    }

    private Border ListPane()
    {
        var lists = TaskLists.Live(AppState.Current.Settings.TaskLists);
        var pending = TaskLists.Pending(lists);
        long? openId = CurrentLocation.IsInsideList ? CurrentLocation.ListId : null;
        var rows = new StackPanel();
        void Heading(string id, string text)
        {
            var heading = WorkspaceUi.Identify(Ui.Header(text), id, text);
            heading.Margin = new Thickness(6, rows.Children.Count == 0 ? 2 : 10, 0, 4);
            rows.Children.Add(heading);
        }
        void Row(long id, string name, string? icon, TaskList? record, int depth)
        {
            int active = ListMembers(id).Count(i => !i.Done);
            bool selected = openId == id;
            var label = TextLook.Apply(Ui.Text(name, 13.5, selected ? FontWeights.Bold : FontWeights.SemiBold, ListBrush(record), wrap: false),
                TextStyleRules.ListName, 13.5, record?.Color);
            label.Margin = new Thickness(8, 0, 6, 0);
            var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name,
                Ui.Columns("Auto,*,Auto", DeckIcon(icon, record, 28), label, DeckCount(id, active, record)), () => OpenTaskList(id));
            open.Padding = new Thickness(6, 5, 6, 5);
            open.Margin = new Thickness(Math.Min(depth, 6) * 18, 0, 0, 2);
            open.ToolTip = selected ? name + " is open" : "Open " + name;
            if (selected) open.Background = Ui.Res("AccentSoftBrush");
            System.Windows.Automation.AutomationProperties.SetItemStatus(open, selected ? "Open" : "");
            _listButtons[id] = open;
            rows.Children.Add(open);
        }
        var (showPending, showUngrouped) = DeckStanding(pending);
        if (showPending || showUngrouped) Heading("lists-standing-heading", "Always here");
        if (showPending) Row(pending!.Id, pending.Name, pending.Icon, pending, 0);
        if (showUngrouped) Row(TaskLists.UngroupedId, TaskLists.UngroupedName, "🗂", null, 0);
        var below = DeckLists(lists, pending);
        if (below.Count > 0) Heading("lists-all-heading", "All lists");
        foreach (var (list, depth) in below) Row(list.Id, list.Name, list.Icon, list, depth);
        var create = WorkspaceUi.Identify(Ui.Btn("+ New list", () => TaskListEditor.Create(), "A new list on the top level"), "panes-new-list", "New list");
        create.HorizontalAlignment = HorizontalAlignment.Stretch;
        create.Margin = new Thickness(0, 10, 0, 2);
        rows.Children.Add(create);

        var scroll = Ui.Scroll(rows);
        scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(_paneOffset);
        scroll.ScrollChanged += (_, e) => { if (scroll.IsLoaded) _paneOffset = e.VerticalOffset; };
        var pane = Ui.Card(scroll);
        pane.Width = DeckWidth(270);
        pane.Padding = new Thickness(6);
        pane.Margin = new Thickness(0, 0, 12, 0);
        return WorkspaceUi.Identify(pane, "list-pane", "Lists");
    }

    /// <summary>D: every list is a column — Today's Pending and Un-grouped first, then the lists in the chosen order.</summary>
    private UIElement BoardDeck(List<TaskList> lists, TaskList? pending)
    {
        var tree = TaskTree.Of(lists);
        long now = AppState.Current.Now;
        var columns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var (showPending, showUngrouped) = DeckStanding(pending);
        if (showPending) columns.Children.Add(BoardColumn(pending!.Id, pending.Name, pending.Icon, pending, lists, pending, null, null, now));
        if (showUngrouped) columns.Children.Add(BoardColumn(TaskLists.UngroupedId, TaskLists.UngroupedName, "🗂", null, lists, pending, null, null, now));
        foreach (var (list, _) in DeckLists(lists, pending))
        {
            int inside = tree.Descendants(list.Id).Count;
            columns.Children.Add(BoardColumn(list.Id, list.Name, list.Icon, list, lists, pending,
                TaskTree.InsideSummary(inside, inside > 0 ? TasksInAll(tree, list.Id) : 0), tree.InsideText(list.Id), now));
        }
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = columns, Padding = new Thickness(0, 0, 6, 6),
        };
        return WorkspaceUi.Identify(scroll, "board-deck", "Lists as columns");
    }

    private FrameworkElement BoardColumn(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending,
        string? inside, string? path, long now)
    {
        var members = ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done);
        var symbol = Ui.Text(TaskListIcons.Selected(icon), 15, wrap: false);
        symbol.Margin = new Thickness(0, 0, 6, 0);
        var nameCell = DeckListName(id, name, record, lists, 15);
        // The heading says what the column is; "Open ›" shows the whole list with Active, Done, Sort and Filter.
        var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name,
            Ui.Text("Open ›", 12.5, FontWeights.SemiBold, Ui.Res("AccentInkBrush"), wrap: false), () => OpenTaskList(id));
        open.Padding = new Thickness(8, 3, 8, 3);
        open.Margin = new Thickness(6, 0, 0, 0);
        open.ToolTip = $"Open {name}: all its tasks, Active and Done";
        _listButtons[id] = open;
        var bar = DeckBar(done, total, DeckInk(record));
        bar.Margin = new Thickness(0, 8, 0, 4);
        var counts = TextLook.Apply(Ui.Sub(CardLayouts.Counts(done, total)), TextStyleRules.Tag, 12.5);
        var progress = WorkspaceUi.Identify(Ui.Stack(bar, counts), $"task-list-progress-{id}", "Progress of " + name);
        var chips = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var chip in DeckListChips(id, record, pending, inside, path)) chips.Children.Add(chip);
        var icons = DeckListIcons(id, name, record);
        icons.Margin = new Thickness(0, 6, 0, 0);
        icons.HorizontalAlignment = WorkspaceUi.Side;
        var head = new Border
        {
            Background = DeckSoft(record), Padding = new Thickness(12, 10, 10, 10), CornerRadius = new CornerRadius(7, 7, 0, 0),
            Child = Ui.Stack(Ui.Columns("Auto,*,Auto,Auto", symbol, nameCell, DeckCount(id, total - done, record), open), progress, chips, icons),
        };
        WorkspaceUi.WatchActionVisibility(head, icons);

        var body = new StackPanel { Margin = new Thickness(10, 10, 10, 10) };
        bool asToday = pending != null && pending.Id == id;
        var active = members.Where(i => !i.Done).OrderBy(i => i.DueAt ?? long.MaxValue).ThenBy(i => i.CreatedAt).ToList();
        var (shown, more) = CardLayouts.Preview(active.Count, CardLayouts.BoardPreview);
        foreach (var item in active.Take(shown)) body.Children.Add(DeckTaskCard(CardLayouts.Rows, item, now, null, asToday, mini: true));
        if (active.Count == 0)
            body.Children.Add(WorkspaceUi.Identify(Ui.Sub(total == 0 ? "No tasks yet" : "Nothing active — all done"), $"board-empty-{id}", "No active tasks"));
        if (CardLayouts.MoreLabel(more, done) is { Length: > 0 } rest)
        {
            var link = WorkspaceUi.Link($"board-more-{id}", "Open list " + name, rest, () => OpenTaskList(id), 12.5, color: Ui.Res("AccentInkBrush"));
            link.HorizontalAlignment = HorizontalAlignment.Left;
            link.Margin = new Thickness(0, 2, 0, 0);
            body.Children.Add(link);
        }
        var add = WorkspaceUi.Identify(Ui.Btn("+ Add task", () => ItemEditor.New(Tab.TASKS, listId: id), "New task in " + name), $"board-add-{id}", "Add task to " + name);
        add.HorizontalAlignment = HorizontalAlignment.Stretch;
        add.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(add);

        var column = Ui.Card(Ui.Stack(head, body));
        column.Padding = new Thickness(0);
        column.Width = DeckWidth(330);
        column.Margin = new Thickness(0, 0, 12, 8);
        column.VerticalAlignment = VerticalAlignment.Top;
        return WorkspaceUi.Identify(column, $"board-column-{id}", name);
    }
}
