using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// 2.46 (round 9, approved 20 Dec 2026): the list cards and task cards of the Tasks page in four layouts, chosen in
/// Settings → Appearance → List and task cards (<see cref="CardLayouts"/>). A · Compact rows, B · Tiles,
/// C · Two panes, D · Board; Classic is the card of 2.45 in <see cref="ListCard"/> and <see cref="ItemCard"/>.
/// Round 9c (approved 20 Dec 2026), in every layout: a card has one line of facts, left aligned in columns that
/// line up down the deck (<see cref="DeckAlign"/>), and its action icons on the line below. Done is one of those
/// icons, so the box on a task card selects it; the line above the cards acts on every selected task
/// (<see cref="CardSelection"/>).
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

    // ───────────── The line of facts ─────────────

    /// <summary>One card's line of facts: the name, the cells that line up down the deck, the progress bar, the tags.</summary>
    private sealed class DeckLine
    {
        public required string Kind;
        /// <summary>What a card puts in its layout. It is as wide as the room the line has, also while the line needs more.</summary>
        public required Grid Slot;
        public required Grid Grid;
        public required FrameworkElement Name;
        public required FrameworkElement[] Cells;
        public FrameworkElement? Bar;
        public required StackPanel Tags;
        public required Border More;
        public required TextBlock MoreText;
        /// <summary>How far to the right of its deck's edge this card starts (a list inside a list).</summary>
        public double Indent;
        public double NameWidth, CellsWidth, BarWidth;
        public double[] CellWidths = Array.Empty<double>();
        public double[] TagWidths = Array.Empty<double>();
        /// <summary>What the cells that stepped aside say (a card too narrow for them); the "+n" tag counts them too.</summary>
        public List<string> Folded = new();
        public CardLayouts.LineFit? Shown;
        /// <summary>The lines this one lines up with (itself included).</summary>
        public List<DeckLine> Group = new();
    }

    // The lines and task cards built by this refresh: the lines wait for DeckAlign, the tasks for the select line.
    private readonly List<DeckLine> _deckLines = new();
    private readonly List<Item> _deckTasks = new();
    private const double ColumnGap = 12, MoreWidth = 44;

    /// <summary>The least and the most a name column is wide, by the kind of line.</summary>
    private static (double Least, double Most) NameLimits(string kind) => kind switch
    {
        "list-row" => (160, 320),
        "list-tile" => (120, 200),
        "task-" + CardLayouts.Tiles => (140, 220),
        "task-" + CardLayouts.Panes => (180, 320),
        "task-mini" => (120, 190),
        _ when kind.StartsWith("board-head", StringComparison.Ordinal) => (80, 230),
        _ => (180, 360),
    };

    /// <summary>A fixed width that grows with the text size chosen for the whole app (step 6), so words still fit.</summary>
    private static double DeckWidth(double drawn) => drawn * Math.Clamp(TextLook.Size(100) / 100, 1, 1.5);

    /// <summary>A name on one line: a long one ends in "…" and says the rest when pointed at.</summary>
    private static T OneLine<T>(T name, string full, bool pencil = true) where T : FrameworkElement
    {
        static void Trim(TextBlock text, string tip)
        {
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.ToolTip ??= tip;
        }
        switch (name)
        {
            case TextBlock text: Trim(text, full); break;
            case Button { Content: TextBlock label }: Trim(label, full); break;
            case Button { Content: Grid parts }:
                var words = parts.Children.OfType<TextBlock>().ToList();
                if (words.Count > 0) Trim(words[0], full);
                // A small card has no room for the pencil; a click on the name still edits.
                if (!pencil) foreach (var mark in words.Skip(1)) mark.Visibility = Visibility.Collapsed;
                break;
        }
        return name;
    }

    /// <summary>
    /// Builds a card's line of facts. Until <see cref="DeckAlign"/> sets the widths the columns size to their content.
    /// </summary>
    private DeckLine Line(string kind, FrameworkElement name, IReadOnlyList<FrameworkElement?> cells, FrameworkElement? bar,
        IEnumerable<UIElement> tags, string moreId, double indent = 0)
    {
        var grid = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        int column = 0;
        void Put(FrameworkElement element, GridLength width)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Grid.SetColumn(element, column++);
            element.HorizontalAlignment = HorizontalAlignment.Left;
            element.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(element);
        }
        name.Margin = new Thickness(0, 0, ColumnGap, 0);
        Put(name, GridLength.Auto);
        var filled = cells.Select(cell => cell ?? new Border()).ToArray();
        foreach (var cell in filled) Put(cell, GridLength.Auto);
        if (bar != null) Put(bar, GridLength.Auto);
        var host = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var tag in tags) host.Children.Add(tag);
        var moreText = Ui.Text("", 11.5, FontWeights.SemiBold, Ui.Res("InkSubtleBrush"), wrap: false);
        var more = new Border
        {
            Background = Ui.Res("SurfaceBrush"), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 2, 6, 2), VerticalAlignment = VerticalAlignment.Center, Child = moreText, Visibility = Visibility.Collapsed,
        };
        WorkspaceUi.Identify(more, moreId, "More tags");
        host.Children.Add(more);
        Put(host, new GridLength(1, GridUnitType.Star));
        // A line that needs more room than it has is drawn at the width it needs and cut off; the slot around it
        // keeps the width there really is, which is what the fit goes by.
        var slot = new Grid();
        slot.Children.Add(grid);
        var line = new DeckLine { Kind = kind, Slot = slot, Grid = grid, Name = name, Cells = filled, Bar = bar, Tags = host, More = more, MoreText = moreText, Indent = indent };
        _deckLines.Add(line);
        slot.SizeChanged += (_, _) => FitLine(line);
        return line;
    }

    /// <summary>
    /// Lines the cards of a deck up: every column is as wide as its widest value on this page (within limits), so
    /// the same fact starts at the same place on every card. Lines of one kind line up with each other.
    /// </summary>
    private void DeckAlign()
    {
        static double Wide(FrameworkElement element)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(element.DesiredSize.Width);
        }
        double cap = DeckWidth(230);
        foreach (var group in _deckLines.GroupBy(line => line.Kind).ToList())
        {
            var lines = group.ToList();
            var (least, most) = NameLimits(group.Key);
            double name = lines.Max(line => Wide(line.Name) + line.Indent);
            int count = lines.Max(line => line.Cells.Length);
            var cells = new double[count];
            for (int i = 0; i < count; i++)
            {
                double widest = lines.Max(line => i < line.Cells.Length ? Wide(line.Cells[i]) : 0);
                cells[i] = widest > 0 ? Math.Min(widest, cap) + ColumnGap : 0;
            }
            double bar = lines.Max(line => line.Bar == null ? 0 : Wide(line.Bar));
            if (bar > 0) bar += ColumnGap;
            foreach (var line in lines)
            {
                line.Group = lines;
                line.NameWidth = CardLayouts.Column(new[] { name }, DeckWidth(least), DeckWidth(most), line.Indent);
                line.CellWidths = cells.Take(line.Cells.Length).ToArray();
                line.CellsWidth = line.CellWidths.Sum();
                line.BarWidth = line.Bar == null ? 0 : bar;
                line.TagWidths = line.Tags.Children.OfType<FrameworkElement>().Where(tag => tag != line.More).Select(Wide).ToArray();
                var columns = line.Grid.ColumnDefinitions;
                columns[0].Width = new GridLength(line.NameWidth);
                for (int i = 0; i < line.Cells.Length; i++) columns[1 + i].Width = new GridLength(cells[i]);
                if (line.Bar != null) columns[1 + line.Cells.Length].Width = new GridLength(bar);
                line.Shown = null;
                FitLine(line);
            }
        }
        _deckLines.Clear();
    }

    /// <summary>Shows what the line has room for (<see cref="CardLayouts.Fit"/>): it never wraps to a second line.</summary>
    private static void FitLine(DeckLine line)
    {
        if (line.NameWidth <= 0) return;
        var fit = CardLayouts.Fit(line.Slot.ActualWidth, line.NameWidth, CardLayouts.MinName, line.CellsWidth, line.BarWidth, line.TagWidths, MoreWidth);
        if (fit == line.Shown) return;
        line.Shown = fit;
        var columns = line.Grid.ColumnDefinitions;
        // A name is trimmed only as a last resort. When one card has to, the cards it lines up with give the same
        // room away, so the columns after the name still start at the same place on every card.
        // A line that is still too long with its name at the least lets its cells give way from the end
        // (CardLayouts.Squeeze): the day added or the done count is cut with "…", and in a very narrow card steps
        // aside and is counted by the "+n" tag. The same on every card it lines up with.
        double cut = 0, squeeze = 0;
        foreach (var each in line.Group)
            if (each.Shown is { } shown)
            {
                cut = Math.Max(cut, each.NameWidth - shown.NameWidth);
                squeeze = Math.Max(squeeze, shown.Short);
            }
        if (line.Bar != null)
        {
            line.Bar.Visibility = fit.Bar ? Visibility.Visible : Visibility.Collapsed;
            columns[1 + line.Cells.Length].Width = new GridLength(fit.Bar ? line.BarWidth : 0);
        }
        squeeze = Math.Ceiling(squeeze);
        static bool Aside(DeckLine each, double[] kept) => kept.Where((width, i) => width <= 0 && each.CellWidths[i] > 0).Any();
        // A card without tags has kept no room for the "+n" tag: once a cell steps aside it needs that room too.
        bool roomForMore = squeeze > 0 && line.Group.Any(each => each.TagWidths.Length == 0
            && Aside(each, CardLayouts.Squeeze(each.NameWidth - cut, each.CellWidths, squeeze).Cells));
        if (roomForMore) squeeze += MoreWidth;
        foreach (var each in line.Group)
        {
            var (named, kept) = CardLayouts.Squeeze(Math.Max(Math.Min(each.NameWidth, CardLayouts.FloorName), each.NameWidth - cut), each.CellWidths, squeeze);
            var width = new GridLength(named);
            if (each.Grid.ColumnDefinitions[0].Width != width) each.Grid.ColumnDefinitions[0].Width = width;
            var aside = new List<string>();
            for (int i = 0; i < kept.Length; i++)
            {
                var cell = new GridLength(kept[i]);
                if (each.Grid.ColumnDefinitions[1 + i].Width != cell) each.Grid.ColumnDefinitions[1 + i].Width = cell;
                if (kept[i] <= 0 && each.CellWidths[i] > 0 && TagText(each.Cells[i]) is { Length: > 0 } words) aside.Add(words);
            }
            each.Folded = aside;
            Chip(each);
        }
    }

    /// <summary>Shows the tags the line has room for and the "+n" tag for the rest: the tags and the cells that stepped aside.</summary>
    private static void Chip(DeckLine line)
    {
        var tags = line.Tags.Children.OfType<FrameworkElement>().Where(tag => tag != line.More).ToList();
        int shown = Math.Min(line.Shown?.Tags ?? tags.Count, tags.Count);
        var folded = new List<string>(line.Folded);
        for (int i = 0; i < tags.Count; i++)
        {
            bool show = i < shown;
            tags[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show && TagText(tags[i]) is { Length: > 0 } words) folded.Add(words);
        }
        int hidden = tags.Count - shown + line.Folded.Count;
        line.More.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        line.MoreText.Text = CardLayouts.MoreTags(hidden);
        line.More.ToolTip = folded.Count > 0 ? string.Join("\n", folded) : null;
    }

    /// <summary>What a folded tag says, for the "+n" tag's tooltip: its text, else its name or its own tooltip.</summary>
    private static string TagText(FrameworkElement tag) => tag switch
    {
        TextBlock text => text.Text,
        Border { Child: TextBlock text } => text.Text,
        _ when AutomationProperties.GetName(tag) is { Length: > 0 } name => name,
        _ when tag.ToolTip is string { Length: > 0 } tip => tip,
        ContentControl { Content: string words } => words,
        Panel panel => string.Join(" · ", panel.Children.OfType<FrameworkElement>().Where(part => part.Visibility == Visibility.Visible).Select(TagText).Where(words => words.Length > 0)),
        _ => "",
    };

    /// <summary>
    /// The same icons in a row that goes on to the next line when the card is too narrow for them (Two panes in a
    /// small window), so none is cut off.
    /// </summary>
    private static WrapPanel Wrapping(StackPanel row)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = row.Margin, HorizontalAlignment = row.HorizontalAlignment, VerticalAlignment = row.VerticalAlignment };
        foreach (var icon in row.Children.OfType<UIElement>().ToList())
        {
            row.Children.Remove(icon);
            wrap.Children.Add(icon);
        }
        return WorkspaceUi.Identify(wrap, AutomationProperties.GetAutomationId(row), AutomationProperties.GetName(row));
    }

    // ───────────── Shared parts ─────────────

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
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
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
            // In a narrow cell a long tag ends in "…" and says the rest when pointed at, instead of being cut.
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
            return OneLine(edit, name);
        }
        var text = TextLook.Apply(Ui.Text(name, size, FontWeights.SemiBold, ListBrush(record)), TextStyleRules.ListName, size, record?.Color);
        text.IsHitTestVisible = false;
        return OneLine(text, name);
    }

    /// <summary>
    /// Design 12.2 B (approved 21 Dec 2026, "match the task cards"): the list's name fills the card's width, up to two
    /// lines and then "…"; its counts, progress and tags follow right after the last word and go on to the next line
    /// when there is no room. Nothing is folded into "+n" and nothing lines up in columns any more.
    /// </summary>
    private static NameFlow ListFlow(long id, string name, TaskList? record, List<TaskList> lists, int done, int total,
        IEnumerable<Border> chips, bool withBar)
    {
        var labels = new List<FrameworkElement>();
        FrameworkElement shown;
        TextBlock words;
        if (TaskWorkspaceRules.ListNameEditable(record, lists))
        {
            var edit = WorkspaceUi.Link($"edit-task-list-{id}", "Edit list " + name, name, () => TaskListEditor.Edit(record!), 15,
                color: ListBrush(record), part: TextStyleRules.ListName, listHex: record?.Color);
            edit.ToolTip = "Click the name to edit this list";
            words = (TextBlock)edit.Content;
            shown = edit;
            // The pencil follows the last word of the name, as on a task card; a click on it reaches the card.
            var pencil = Ui.Glyph(Glyphs.Edit, 12, Ui.Res("InkHintBrush"));
            pencil.IsHitTestVisible = false;
            labels.Add(WorkspaceUi.Identify(pencil, $"edit-task-list-pencil-{id}", "Click the name to edit"));
        }
        else
        {
            shown = words = TextLook.Apply(Ui.Text(name, 15, FontWeights.SemiBold, ListBrush(record)), TextStyleRules.ListName, 15, record?.Color);
            words.IsHitTestVisible = false;
        }
        words.ToolTip = name;
        var pills = DeckPills(id, done, total, record);
        var counts = pills.Children.OfType<FrameworkElement>().ToList();
        pills.Children.Clear();
        labels.AddRange(counts);
        if (withBar && total > 0) labels.Add(DeckProgress(id, name, done, total, record, 80));
        labels.AddRange(chips);
        var flow = new NameFlow(shown, words, labels) { VerticalAlignment = VerticalAlignment.Center };
        return WorkspaceUi.Identify(flow, $"task-list-line-{id}", name);
    }

    private static WrapPanel DeckListIcons(long id, string name, TaskList? record) =>
        Wrapping(WorkspaceUi.InlineIcons($"task-list-icons-{id}", "Actions for " + name, ListMenu(record, id), action => $"{action}-{id}"));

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
            chips.Add(DeckChip("🔔 " + PendingAlarm.Head(AppState.Current.Settings.PendingAlarm, AppState.Current.Now), "task-list-alarm-tag", "Alarm"));
            chips.Add(DeckChip("Default list · references", "task-list-default-tag", "Default list"));
        }
        if (record == null && id == TaskLists.UngroupedId)
            chips.Add(DeckChip("Tasks added without a list", "task-list-ungrouped-tag", "Tasks added without a list"));
        if (!string.IsNullOrEmpty(inside)) chips.Add(DeckChip("📁 " + inside, $"task-list-inside-{id}", inside));
        if (!string.IsNullOrEmpty(path)) chips.Add(DeckChip("in " + path, $"task-list-path-{id}", "Inside " + path));
        return chips;
    }

    /// <summary>
    /// Round 9c: the counts as tags, what is left to do first — "4 active" in the list's colour, "✓ 2 done" in green
    /// (left out while nothing is done), or "No tasks yet".
    /// </summary>
    private static StackPanel DeckPills(long id, int done, int total, TaskList? record, Brush? soft = null)
    {
        var pills = Ui.Row();
        pills.IsHitTestVisible = false;
        if (total <= 0)
        {
            pills.Children.Add(DeckChip(CardLayouts.NoTasks, $"task-list-empty-{id}", CardLayouts.NoTasks));
            return pills;
        }
        string active = CardLayouts.ActiveText(done, total);
        pills.Children.Add(DeckChip(active, $"task-list-active-{id}", active, DeckInk(record), soft ?? DeckSoft(record)));
        if (CardLayouts.DoneText(done, total) is { Length: > 0 } finished)
            pills.Children.Add(DeckChip("✓ " + finished, $"task-list-done-{id}", finished,
                TextLook.Meaning(Ui.Res("SuccessBrush"), Ui.Res("InkSubtleBrush")), TextLook.Meaning(Ui.Res("SuccessSoftBrush"), Ui.Res("SurfaceBrush"))));
        return pills;
    }

    private static ProgressBar DeckBar(int done, int total, Brush ink) => new()
    {
        Minimum = 0, Maximum = Math.Max(1, total), Value = Math.Min(done, total), Height = 5, Foreground = ink,
        Background = Ui.Res("SurfaceBrush"), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };

    /// <summary>The progress bar with its percentage after it. A list without tasks has an empty cell, so the tags still line up.</summary>
    private static FrameworkElement DeckProgress(long id, string name, int done, int total, TaskList? record, double width = 110)
    {
        if (total <= 0) return new Border();
        var bar = DeckBar(done, total, DeckInk(record));
        bar.Width = DeckWidth(width);
        var percent = TextLook.Apply(Ui.Sub(CardLayouts.Percent(done, total)), TextStyleRules.Tag, 12.5);
        percent.TextWrapping = TextWrapping.NoWrap;
        percent.Margin = new Thickness(8, 0, 0, 0);
        var progress = Ui.Row(bar, percent);
        progress.IsHitTestVisible = false;
        return WorkspaceUi.Identify(progress, $"task-list-progress-{id}", "Progress of " + name);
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
    /// Lines the cards built so far up (<see cref="DeckAlign"/>). Tiles sit side by side: the run of tiles between
    /// two headings goes into one wrapping row. Other cards stay one under the other.
    /// </summary>
    private StackPanel DeckGrouped(StackPanel cards)
    {
        DeckAlign();
        var children = cards.Children.Cast<UIElement>().ToList();
        if (!children.Any(IsTile)) return cards;
        cards.Children.Clear();
        WrapPanel? row = null;
        foreach (var child in children)
        {
            if (!IsTile(child)) { row = null; cards.Children.Add(child); continue; }
            if (row == null)
            {
                var tiles = row = new WrapPanel();
                tiles.SizeChanged += (_, e) => FitTiles(tiles, e.NewSize.Width);
                cards.Children.Add(row);
            }
            row.Children.Add(child);
        }
        return cards;
    }

    /// <summary>
    /// A tile is 560 px wide, or as wide as the page when the page is narrower (a small window): no tile is cut
    /// off at the page's edge, and its line of facts folds to the width that can be seen.
    /// </summary>
    private static void FitTiles(WrapPanel row, double room)
    {
        if (!(room > 0)) return;
        foreach (var tile in row.Children.OfType<FrameworkElement>())
        {
            double width = Math.Max(160, Math.Min(DeckWidth(560), room - tile.Margin.Left - tile.Margin.Right));
            if (!(Math.Abs(tile.Width - width) < 0.5)) tile.Width = width;
        }
    }

    private static bool IsTile(UIElement element) => element is FrameworkElement { Tag: string tag } && tag == TileTag;

    // ───────────── List cards: A · Compact rows and B · Tiles ─────────────

    private FrameworkElement DeckListCard(string style, long id, string name, string? icon, TaskList? record, List<TaskList> lists,
        TaskList? pending, CardPlace? place) =>
        style == CardLayouts.Tiles ? TileListCard(id, name, icon, record, lists, pending, place)
            : RowListCard(id, name, icon, record, lists, pending, place);

    /// <summary>
    /// A: the list's icon, then its name across the card's width (up to two lines, then "…") with the counts,
    /// progress and tags right after it (design 12.2 B, approved 21 Dec 2026), and the action icons under it.
    /// </summary>
    private FrameworkElement RowListCard(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending, CardPlace? place)
    {
        var members = ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done);
        var line = ListFlow(id, name, record, lists, done, total, DeckListChips(id, record, pending, place?.Inside, place?.Path), withBar: true);
        var icons = DeckListIcons(id, name, record);
        icons.HorizontalAlignment = WorkspaceUi.Side;
        icons.Margin = new Thickness(0, 4, 0, 0);
        var body = Ui.Stack(line, icons);
        body.Margin = new Thickness(10, 0, 0, 0);
        var card = DeckOpenCard(id, name, Ui.Columns("Auto,*", DeckIcon(icon, record, 32), body), new Thickness(10, 7, 12, 7), 44);
        card.Margin = new Thickness(0, 0, 0, 4);
        WorkspaceUi.WatchActionVisibility(card, icons);
        return Levelled(card, place, id, name, top: 6);
    }

    /// <summary>B: a tile — the progress ring, then one line with the name, the counts and the tags; the icons under it.</summary>
    private FrameworkElement TileListCard(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending, CardPlace? place)
    {
        var members = ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done);
        var percent = Ui.Text(CardLayouts.Percent(done, total), 10.5, FontWeights.SemiBold, wrap: false);
        var ring = Ui.Ring(CardLayouts.Fraction(done, total), 44, DeckInk(record), Ui.Res("SurfaceBrush"), percent, 5);
        ring.IsHitTestVisible = false;
        ring.VerticalAlignment = VerticalAlignment.Top;
        WorkspaceUi.Identify(ring, $"task-list-progress-{id}", "Progress of " + name);
        // A tile cannot step to the right, so a list inside another list says where it is.
        string? path = place?.Path ?? (place is { Depth: > 0 } ? TaskTree.Of(lists).InsideText(id) : null);
        // Design 12.2 B: the name across the tile, up to two lines, the counts and tags right after it.
        var line = ListFlow(id, name, record, lists, done, total, DeckListChips(id, record, pending, place?.Inside, path), withBar: false);
        line.MinHeight = 28;
        var icons = DeckListIcons(id, name, record);
        // A wrap panel: in a tile narrowed by a small window the icons, then "Show the lists inside", go on to the next line.
        var under = new WrapPanel { Orientation = Orientation.Horizontal };
        under.Children.Add(icons);
        if (place?.Open is bool isOpen)
        {
            var arrow = WorkspaceUi.Action($"task-list-toggle-{id}", (isOpen ? "Hide" : "Show") + " the lists inside " + name,
                Ui.Text(isOpen ? "▾ Hide the lists inside" : "▸ Show the lists inside", 12, FontWeights.SemiBold, Ui.Res("AccentInkBrush"), wrap: false),
                () => ToggleBranch(id));
            arrow.Padding = new Thickness(6, 2, 6, 2);
            arrow.Margin = new Thickness(8, 0, 0, 0);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            under.Children.Add(arrow);
        }
        under.HorizontalAlignment = WorkspaceUi.Side;
        under.Margin = new Thickness(0, 4, 0, 0);
        var body = Ui.Stack(line, under);
        body.Margin = new Thickness(10, 0, 0, 0);
        var card = DeckOpenCard(id, name, Ui.Columns("Auto,*", ring, body), new Thickness(12, 9, 12, 9), 70);
        card.Width = DeckWidth(560);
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

    /// <summary>
    /// The task's date as a tag whose colour says what it means: overdue red, today amber, later blue. The small
    /// calendar in front marks it as the due date (round 9c).
    /// </summary>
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
        var chip = DeckChip((returns ? "Returns " : "") + text, $"task-due-{item.Id}", "Due " + text,
            TextLook.Meaning(Ui.Res(ink), Ui.Res("InkSubtleBrush")), TextLook.Meaning(Ui.Res(soft), Ui.Res("SurfaceBrush")));
        if (chip.Child is TextBlock label)
        {
            chip.Child = null;
            chip.ToolTip = returns ? "Returns " + text : "Due " + text;
            var mark = Ui.Glyph(Glyphs.Calendar, 11, label.Foreground);
            mark.Margin = new Thickness(0, 0, 5, 0);
            mark.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = Ui.Columns("Auto,*", mark, label);
        }
        return chip;
    }

    /// <summary>
    /// A task in one of the new layouts (round 9c): the box that selects it, one line — name, due date, day added,
    /// other tags — and the action icons on the line below. <paramref name="mini"/>: the card of a board column.
    /// </summary>
    private Border DeckTaskCard(string style, Item item, long now, Button? taskBadge, bool asToday, bool mini = false)
    {
        string key = DoneFlow.Key(item);
        bool picked = _picked.Contains(item.Id);
        _deckTasks.Add(item);
        var title = OneLine(TitleButton(item, mini ? 14 : 15), item.Title, pencil: !mini);

        // "Added Tue, 08 Dec, 19:05" in green: the day the task was created, never the day it was edited.
        TextBlock? added = null;
        if (AddedText(item, now) is { Length: > 0 } addedOn)
        {
            // A card in a board column has room for the day; the time is said when the day is pointed at.
            string addedShown = mini ? CardLayouts.AddedDay(addedOn) : addedOn;
            added = TextLook.Apply(Ui.Text(addedShown, 12.5, color: TextLook.Meaning(Ui.Res("SuccessBrush"), Ui.Res("InkSubtleBrush")), wrap: false),
                TextStyleRules.TaskMeta, 12.5, ListHex(item));
            added.TextTrimming = TextTrimming.CharacterEllipsis;
            added.ToolTip = addedOn;
            WorkspaceUi.Identify(added, $"task-added-{item.Id}", addedOn);
        }

        // The tags of varying length come last: the list (where tasks of several lists are shown), then the rest.
        var tags = new List<UIElement>();
        if (taskBadge != null && !mini) { taskBadge.Margin = new Thickness(0, 0, 8, 0); taskBadge.VerticalAlignment = VerticalAlignment.Center; tags.Add(taskBadge); }
        foreach (var tag in TagList(item, now, asToday))
        {
            if (tag is FrameworkElement element) element.Margin = new Thickness(0, 2, 6, 2);
            tags.Add(tag);
        }
        if (!mini && !string.IsNullOrWhiteSpace(item.Notes))
        {
            var note = Ui.Sub(item.Notes.Trim().Replace('\n', ' '));
            note.TextWrapping = TextWrapping.NoWrap;
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            note.MaxWidth = 260;
            note.VerticalAlignment = VerticalAlignment.Center;
            note.ToolTip = item.Notes.Trim();
            TextLook.Apply(note, TextStyleRules.TaskMeta, 12.5, ListHex(item));
            tags.Add(WorkspaceUi.Identify(note, $"task-meta-{item.Id}", note.Text));
        }
        var line = Line(mini ? "task-mini" : "task-" + style, title, new FrameworkElement?[] { DueChip(item, now, asToday), added }, null, tags, $"task-more-{item.Id}");
        line.Slot.MinHeight = 26;

        // The icons, on their own line under the facts. While Done counts down, Undo is there instead.
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        if (DoneFlow.Strip(key) is { } strip) actions.Children.Add(strip);
        var rowActions = Wrapping(RowActions(item, asToday));
        rowActions.Margin = new Thickness(0);
        actions.Children.Add(rowActions);
        actions.HorizontalAlignment = WorkspaceUi.Side;
        actions.Margin = new Thickness(0, 3, 0, 0);
        WorkspaceUi.Identify(actions, $"task-icon-line-{item.Id}", "Actions for " + item.Title);

        var card = Ui.Card(Ui.Columns("Auto,*", PickBox(item, picked), Ui.Stack(line.Slot, actions)));
        card.Padding = mini ? new Thickness(10, 7, 8, 6) : style == CardLayouts.Rows ? new Thickness(12, 6, 12, 5) : new Thickness(12, 8, 12, 7);
        card.Margin = new Thickness(0, 0, 0, mini ? 6 : 4);
        if (!mini && style == CardLayouts.Tiles)
        {
            card.Width = DeckWidth(560);
            card.Margin = new Thickness(0, 0, 12, 12);
            card.VerticalAlignment = VerticalAlignment.Top;
            card.Tag = TileTag;
        }
        WorkspaceUi.Identify(card, $"task-card-{item.Id}", item.Title);
        if (picked)
        {
            // A selected card is tinted, and its icons show even when icons are set to show on hover.
            card.Background = Ui.Res("AccentSoftBrush");
            AutomationProperties.SetItemStatus(card, "Selected");
        }
        else WorkspaceUi.WatchActionVisibility(card, rowActions);
        if (item.Personal) card.BorderBrush = Ui.Res("AccentSoftBrush");
        return DoneFlow.Track(card, key);
    }

    // ───────────── Selecting several task cards ─────────────

    // The selected tasks of the page shown, the order its cards are drawn in, and the last box clicked (for Shift).
    private static HashSet<long> _picked = new();
    private static List<long> _pickOrder = new();
    private static long? _pickAnchor, _pickFocus;
    private static string _pickedAt = "";
    // Done pressed for several tasks at once: their countdowns, for the one Undo on the line above the cards.
    private static readonly HashSet<string> _bulkDone = new();

    private static void Repaint() => (App.Current.Main.Page.Content as IPage)?.Refresh();

    /// <summary>
    /// The start of every refresh: the lines and task cards of the page before are not this page's, and a selection
    /// belongs to the page it was made on — another list, Active or Done, or a search starts with nothing selected.
    /// </summary>
    private void DeckBegin()
    {
        _deckLines.Clear();
        _deckTasks.Clear();
        if (_tab != Tab.TASKS) return;
        string place = $"{CurrentLocation}|{_doneView}|{Searching}";
        if (place == _pickedAt) return;
        _pickedAt = place;
        _picked = new HashSet<long>();
        _pickAnchor = null;
        _bulkDone.Clear();
    }

    /// <summary>The selected task ids, for the smoke test.</summary>
    internal static IReadOnlyCollection<long> Picked => _picked;

    internal static void ClearPicked()
    {
        if (_picked.Count == 0) return;
        _picked = new HashSet<long>();
        _pickAnchor = null;
        Repaint();
    }

    /// <summary>The box on a task card. It selects the card; Done is the first icon on the line below.</summary>
    private static CheckBox PickBox(Item item, bool picked)
    {
        var box = Ui.Check(picked, _ => Pick(item.Id), "Select this task. Shift+click also takes every task from the last one ticked to this one.");
        WorkspaceUi.Identify(box, $"select-task-{item.Id}", (picked ? "Selected: " : "Select: ") + item.Title);
        box.Click += (_, e) => e.Handled = true;
        box.VerticalAlignment = VerticalAlignment.Top;
        box.Margin = new Thickness(0, 3, 10, 0);
        // The page is redrawn after a tick; the keyboard stays on the box that was ticked.
        if (_pickFocus == item.Id)
            box.Loaded += (_, _) => { if (_pickFocus == item.Id) { _pickFocus = null; box.Focus(); } };
        return box;
    }

    private static void Pick(long id)
    {
        bool range = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        _picked = range ? CardSelection.Range(_picked, _pickOrder, _pickAnchor, id) : CardSelection.Toggle(_picked, id);
        _pickAnchor = id;
        _pickFocus = id;
        Repaint();
    }

    /// <summary>
    /// Puts the select line above the task cards drawn by this refresh. It is always there, so cards do not jump
    /// when the first one is ticked. Pages without task cards of the new layouts are returned as they are.
    /// </summary>
    /// <param name="kind">"active" or "done" inside a list; nothing where both are shown.</param>
    private UIElement WithSelectBar(ScrollViewer scroll, string? kind)
    {
        var tasks = _deckTasks.GroupBy(i => i.Id).Select(g => g.First()).ToList();
        _deckTasks.Clear();
        if (tasks.Count == 0) return scroll;
        _pickOrder = tasks.Select(i => i.Id).ToList();
        _picked = CardSelection.Prune(_picked, _pickOrder);
        if (_pickAnchor is long anchor && !_pickOrder.Contains(anchor)) _pickAnchor = null;

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        // The cards go in first, so the page's scroll position is still read from and restored to them.
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);
        var bar = SelectBar(tasks, kind);
        Grid.SetRow(bar, 0);
        grid.Children.Add(bar);
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase) return;
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                _picked = new HashSet<long>(_pickOrder);
                e.Handled = true;
                Repaint();
            }
            else if (e.Key == Key.Escape && _picked.Count > 0)
            {
                e.Handled = true;
                ClearPicked();
            }
        };
        return WorkspaceUi.Identify(grid, "deck-with-select", "Tasks");
    }

    /// <summary>
    /// The line above the cards: the box that selects everything, the count, and — while cards are selected — the
    /// icons that act on all of them. While Done counts down for them it shows one Undo for all.
    /// </summary>
    private static Border SelectBar(List<Item> tasks, string? kind)
    {
        var chosen = tasks.Where(i => _picked.Contains(i.Id)).ToList();
        _bulkDone.RemoveWhere(k => !DoneFlow.IsPending(k));
        int moving = _bulkDone.Count;
        bool lit = chosen.Count > 0 || moving > 0;

        var all = Ui.Check(false, _ => { _picked = CardSelection.ToggleAll(_picked, _pickOrder); _pickAnchor = null; Repaint(); }, "Select every task shown (Ctrl+A)");
        all.IsChecked = CardSelection.AllState(chosen.Count, tasks.Count);
        WorkspaceUi.Identify(all, "deck-select-all", "Select all tasks shown");
        all.Click += (_, e) => e.Handled = true;
        all.Margin = new Thickness(0, 0, 8, 0);
        var text = Ui.Text(CardSelection.Text(chosen.Count, tasks.Count, kind, moving), 13, FontWeights.SemiBold,
            lit ? Ui.Res("AccentInkBrush") : Ui.Res("InkBrush"), wrap: false);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 12, 0);
        WorkspaceUi.Identify(text, "deck-select-text", text.Text);
        // As tall as the round icons, so the line is the same height with and without them and no card moves.
        // In a pane too narrow for one line (Two panes in a small window) the icons go on to the next line: every
        // action stays in reach.
        var row = new WrapPanel { Orientation = Orientation.Horizontal, MinHeight = 36 };
        row.Children.Add(all);
        row.Children.Add(text);
        FrameworkElement line = row;

        if (moving > 0)
        {
            var undo = WorkspaceUi.Action("deck-bulk-undo", "Undo, keep them active",
                Ui.Text("UNDO", 12.5, FontWeights.ExtraBold, Ui.Res("SuccessBrush"), wrap: false), () =>
                {
                    var keys = _bulkDone.ToList();
                    _bulkDone.Clear();
                    DoneFlow.Batch(() => { foreach (var k in keys) DoneFlow.Cancel(k); });
                });
            undo.Padding = new Thickness(10, 3, 10, 3);
            undo.VerticalAlignment = VerticalAlignment.Center;
            undo.ToolTip = "Undo for all of them: every task stays active";
            row.Children.Add(undo);
        }
        else if (chosen.Count > 0)
        {
            var lists = AppState.Current.Settings.TaskLists;
            int active = chosen.Count(i => !i.Done);
            var panel = WorkspaceUi.RoundMenu("deck-bulk-panel");
            foreach (var action in CardSelection.Actions(active, chosen.Count - active, chosen.Count(i => !TaskLists.InPending(i, lists))))
            {
                var (name, glyph, tone) = action switch
                {
                    CardSelection.Done => ("Done — every selected task", Glyphs.Check, "green"),
                    CardSelection.Active => ("Back to Active — every selected task", Glyphs.Back, "green"),
                    CardSelection.Today => ("Move the selected tasks to today", Glyphs.Calendar, "orange"),
                    CardSelection.ToPending => ($"Copy the selected tasks to {TaskLists.PendingName}", Glyphs.Bell, "green"),
                    CardSelection.Move => ("Move the selected tasks to another list…", Glyphs.MoveToList, "blue"),
                    _ => ("Delete the selected tasks (to the Bin)…", Glyphs.Delete, "red"),
                };
                string code = action;
                panel.Items.Add(WorkspaceUi.MenuIconAction("deck-bulk-" + code.ToLowerInvariant(), name, glyph, tone, () => Bulk(code),
                    separated: code == CardSelection.Delete));
            }
            var buttons = WorkspaceUi.InlineIcons("deck-bulk-actions-row", "Actions for the selected tasks", panel, id => id);
            var icons = WorkspaceUi.Identify(new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center },
                "deck-bulk-actions", "Actions for the selected tasks");
            foreach (var button in buttons.Children.OfType<UIElement>().ToList())
            {
                buttons.Children.Remove(button);
                icons.Children.Add(button);
            }
            row.Children.Add(icons);
            var clear = WorkspaceUi.Action("deck-select-clear", "Clear the selection", Ui.Text("Clear", 12.5, FontWeights.SemiBold, Ui.Res("AccentInkBrush"), wrap: false), ClearPicked);
            clear.Padding = new Thickness(10, 3, 10, 3);
            clear.Margin = new Thickness(8, 0, 0, 0);
            clear.VerticalAlignment = VerticalAlignment.Center;
            clear.ToolTip = "Clear the selection (Esc)";
            row.Children.Add(clear);
        }
        else
        {
            // Nothing selected: one line, and the hint is the part that is cut short in a narrow pane.
            var hint = Ui.Sub(CardSelection.Hint);
            hint.TextWrapping = TextWrapping.NoWrap;
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.ToolTip = CardSelection.Hint;
            WorkspaceUi.Identify(hint, "deck-select-hint", CardSelection.Hint);
            row.Children.Clear();
            var still = Ui.Columns("Auto,Auto,*", all, text, hint);
            still.MinHeight = 36;
            line = still;
        }
        line.HorizontalAlignment = WorkspaceUi.Side;
        var bar = new Border
        {
            Background = lit ? Ui.Res("AccentSoftBrush") : Ui.Res("SurfaceBrush"), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 2, 10, 2), Margin = new Thickness(0, 0, 0, 6), ClipToBounds = true, Child = line,
        };
        return WorkspaceUi.Identify(bar, "deck-select-bar", "Select tasks");
    }

    /// <summary>One action for every selected task, with one Undo for all of them.</summary>
    /// <param name="only">
    /// Design 12.3: the tasks a palette command or a keyboard shortcut names, in place of the selected ones. Done then
    /// happens at once, with Undo in the message, also for a task that is not on the page.
    /// </param>
    private static void Bulk(string action, IReadOnlyList<Item>? only = null)
    {
        var state = AppState.Current;
        var items = (only?.Select(i => i.Id) ?? _pickOrder.Where(_picked.Contains)).Select(id => state.Item(id))
            .Where(i => i is { DeletedAt: null, Tab: Tab.TASKS }).Select(i => i!).ToList();
        if (items.Count == 0) return;
        void Said(int count, Action undo) => App.Current.Main.Snack(CardSelection.Result(action, count), undo);
        switch (action)
        {
            case CardSelection.Done:
            {
                var active = items.Where(i => !i.Done && !DoneFlow.IsBusy(DoneFlow.Key(i))).ToList();
                if (active.Count == 0) return;
                if (only != null || state.Phone.DelaySec(Tab.TASKS) == 0)
                {
                    // No countdown on the phone: done at once, and the bar at the bottom offers the Undo. The Undo
                    // writes the tasks again as they were, as a newer change: a sync in between cannot bring Done back.
                    // One save and one redraw for all of them, however many are selected.
                    long at = state.Now;
                    state.UpsertMany(active.Select(i => ItemRules.Complete(i, at).Item));
                    Said(active.Count, () => state.UpsertMany(active));
                    return;
                }
                // The phone's Move-to-Done countdown for all of them together; nothing is saved until it ends.
                _bulkDone.Clear();
                DoneFlow.Batch(() =>
                {
                    foreach (var item in active) { _bulkDone.Add(DoneFlow.Key(item)); Toggle(item, true); }
                });
                return;
            }
            case CardSelection.Active:
            {
                var done = items.Where(i => i.Done).ToList();
                if (done.Count == 0) return;
                long at = state.Now;
                state.UpsertMany(done.Select(i => ItemRules.Revive(i, at)));
                Said(done.Count, () => state.UpsertMany(done));
                return;
            }
            case CardSelection.Today:
            {
                var active = items.Where(i => !i.Done).ToList();
                if (active.Count == 0) return;
                state.UpsertMany(active.Select(i => DesktopViews.MoveToTodayAt(i, state.Now, state.Phone.DueMinuteOfDay)));
                Said(active.Count, () => state.UpsertMany(active));
                return;
            }
            case CardSelection.ToPending:
            {
                PendingListId();
                var lists = state.Settings.TaskLists;
                var loose = items.Where(i => !TaskLists.InPending(i, lists)).ToList();
                if (loose.Count == 0) return;
                state.UpsertMany(loose.Select(i => TaskLists.AddToPending(i, lists, state.Now)));
                Said(loose.Count, () => state.UpsertMany(loose));
                return;
            }
            case CardSelection.Move:
                MoveTaskWindow.OpenMany(items);
                return;
            case CardSelection.Delete:
                // The phone's Delete style (approved S3): Undo in the bar at the bottom, or a question first.
                if (state.Phone.ConfirmDelete(Tab.TASKS) && !Ui.Confirm($"Move {CardSelection.Tasks(items.Count)} to the Bin?")) return;
                state.SoftDelete(items);
                Said(items.Count, () => state.UpsertMany(items));
                return;
        }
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
            int step = Math.Min(depth, 6) * 18;
            var label = TextLook.Apply(Ui.Text(name, 13.5, selected ? FontWeights.Bold : FontWeights.SemiBold, ListBrush(record), wrap: false),
                TextStyleRules.ListName, 13.5, record?.Color);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.Margin = new Thickness(8, 0, 8, 0);
            // Round 9c: the count sits in a column right after the names, the same place for every level.
            var count = Ui.Pill(active.ToString(System.Globalization.CultureInfo.InvariantCulture), DeckInk(record), DeckSoft(record), 12, FontWeights.SemiBold);
            count.MinWidth = 30;
            count.HorizontalAlignment = HorizontalAlignment.Left;
            count.ToolTip = active == 1 ? "1 active task" : active + " active tasks";
            if (count.Child is TextBlock number) number.HorizontalAlignment = HorizontalAlignment.Center;
            WorkspaceUi.Identify(count, $"task-list-count-{id}", active + " active");
            var cells = new Grid();
            cells.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(60, DeckWidth(150) - step)) });
            cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var symbol = DeckIcon(icon, record, 28);
            symbol.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(symbol, 0); cells.Children.Add(symbol);
            Grid.SetColumn(label, 1); cells.Children.Add(label);
            Grid.SetColumn(count, 2); cells.Children.Add(count);
            var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name, cells, () => OpenTaskList(id));
            open.Padding = new Thickness(6, 5, 6, 5);
            open.Margin = new Thickness(step, 0, 0, 2);
            open.ToolTip = selected ? name + " is open" : "Open " + name;
            if (selected) open.Background = Ui.Res("AccentSoftBrush");
            AutomationProperties.SetItemStatus(open, selected ? "Open" : "");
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
        create.HorizontalAlignment = WorkspaceUi.Side;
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
        DeckAlign();
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = columns, Padding = new Thickness(0, 0, 6, 6),
        };
        // The same task can stand in two columns (Today's Pending and its own list): it is selected in both.
        return WithSelectBar(WorkspaceUi.Identify(scroll, "board-deck", "Lists as columns"), null);
    }

    private FrameworkElement BoardColumn(long id, string name, string? icon, TaskList? record, List<TaskList> lists, TaskList? pending,
        string? inside, string? path, long now)
    {
        var members = ListMembers(id);
        int total = members.Count, done = members.Count(i => i.Done);
        var symbol = Ui.Text(TaskListIcons.Selected(icon), 15, wrap: false);
        symbol.Margin = new Thickness(0, 0, 6, 0);
        symbol.VerticalAlignment = VerticalAlignment.Center;
        symbol.IsHitTestVisible = false;
        // The heading's own line: the list's symbol and name, the counts, the tags.
        var line = Line("board-head-" + id, Ui.Columns("Auto,*", symbol, DeckListName(id, name, record, lists, 15)),
            new FrameworkElement?[] { DeckPills(id, done, total, record, Ui.Res("CardBrush")) }, null,
            DeckListChips(id, record, pending, inside, path), $"task-list-more-{id}");
        line.Slot.MinHeight = 28;
        // Under it the icons, and "Open ›", which shows the whole list with Active, Done, Sort and Filter.
        var icons = DeckListIcons(id, name, record);
        var open = WorkspaceUi.Action($"open-task-list-{id}", "Open list " + name,
            Ui.Text("Open ›", 12.5, FontWeights.SemiBold, Ui.Res("AccentInkBrush"), wrap: false), () => OpenTaskList(id));
        open.Padding = new Thickness(8, 3, 8, 3);
        open.Margin = new Thickness(8, 0, 0, 0);
        open.VerticalAlignment = VerticalAlignment.Center;
        open.ToolTip = $"Open {name}: all its tasks, Active and Done";
        _listButtons[id] = open;
        var under = Ui.Row(icons, open);
        under.HorizontalAlignment = WorkspaceUi.Side;
        under.Margin = new Thickness(0, 4, 0, 0);
        var head = new Border
        {
            Background = DeckSoft(record), Padding = new Thickness(12, 8, 10, 8), CornerRadius = new CornerRadius(7, 7, 0, 0),
            Child = Ui.Stack(line.Slot, under),
        };
        WorkspaceUi.WatchActionVisibility(head, icons);
        // The progress of the list as a thin line under its heading.
        var bar = DeckBar(done, total, DeckInk(record));
        bar.Height = 4;
        WorkspaceUi.Identify(bar, $"task-list-progress-{id}", "Progress of " + name);
        bar.ToolTip = CardLayouts.Counts(done, total);

        var body = new StackPanel { Margin = new Thickness(10, 10, 10, 10) };
        bool asToday = pending != null && pending.Id == id;
        var active = members.Where(i => !i.Done).OrderBy(i => i.DueAt ?? long.MaxValue).ThenBy(i => i.CreatedAt).ToList();
        var (shown, more) = CardLayouts.Preview(active.Count, CardLayouts.BoardPreview);
        foreach (var item in active.Take(shown)) body.Children.Add(DeckTaskCard(CardLayouts.Rows, item, now, null, asToday, mini: true));
        if (active.Count == 0)
            body.Children.Add(WorkspaceUi.Identify(Ui.Sub(total == 0 ? CardLayouts.NoTasks : "Nothing active — all done"), $"board-empty-{id}", "No active tasks"));
        if (CardLayouts.MoreLabel(more, done) is { Length: > 0 } rest)
        {
            var link = WorkspaceUi.Link($"board-more-{id}", "Open list " + name, rest, () => OpenTaskList(id), 12.5, color: Ui.Res("AccentInkBrush"));
            link.HorizontalAlignment = HorizontalAlignment.Left;
            link.Margin = new Thickness(0, 2, 0, 0);
            body.Children.Add(link);
        }
        var add = WorkspaceUi.Identify(Ui.Btn("+ Add task", () => ItemEditor.New(Tab.TASKS, listId: id), "New task in " + name), $"board-add-{id}", "Add task to " + name);
        add.HorizontalAlignment = WorkspaceUi.Side;
        add.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(add);

        var column = Ui.Card(Ui.Stack(head, bar, body));
        column.Padding = new Thickness(0);
        column.Width = DeckWidth(520);
        column.Margin = new Thickness(0, 0, 12, 8);
        column.VerticalAlignment = VerticalAlignment.Top;
        return WorkspaceUi.Identify(column, $"board-column-{id}", name);
    }
}
