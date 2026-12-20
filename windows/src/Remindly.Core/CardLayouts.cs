namespace Remindly.Core;

/// <summary>One way to draw the list cards and task cards of the Tasks page.</summary>
public sealed record CardLayoutInfo(string Code, string Letter, string Name, string Blurb);

/// <summary>
/// Round 9 (approved 20 Dec 2026, "implement everything with options in settings"): four layouts for the list
/// cards and task cards of the Tasks page in design A, and the cards of 2.45 as "Classic". Pure rules; the Windows
/// app draws them. The choice is this PC's own: never published to the phone and kept on import.
/// Round 9c (approved 20 Dec 2026): in every layout a card has one line of facts, left aligned in columns that
/// line up down the deck, and its action icons on the line below; <see cref="Fit"/> says what gives way when the
/// line is short of room, so it never wraps.
/// </summary>
public static class CardLayouts
{
    /// <summary>A: one slim row per list and per task.</summary>
    public const string Rows = "ROWS";
    /// <summary>B: a grid of tiles with a progress ring.</summary>
    public const string Tiles = "TILES";
    /// <summary>C: the list tree on the left, the open list on the right.</summary>
    public const string Panes = "PANES";
    /// <summary>D: every list is a column of small task cards.</summary>
    public const string Board = "BOARD";
    /// <summary>The cards as they were up to 2.45.</summary>
    public const string Classic = "CLASSIC";
    public const string Default = Rows;

    public static readonly IReadOnlyList<CardLayoutInfo> All = new[]
    {
        new CardLayoutInfo(Rows, "A", "Compact rows", "One slim card per list and per task: the facts on one line, the icons under it."),
        new CardLayoutInfo(Tiles, "B", "Tiles", "A grid of tiles, side by side: every list with its progress ring."),
        new CardLayoutInfo(Panes, "C", "Two panes", "Your lists stay on the left; the open list shows on the right."),
        new CardLayoutInfo(Board, "D", "Board", "Every list is a column with its tasks as cards."),
        new CardLayoutInfo(Classic, "", "Classic", "The cards as they were before 2.46."),
    };

    public static string Normalize(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        return All.Any(l => l.Code == c) ? c : Default;
    }

    public static CardLayoutInfo Info(string? code) => All.First(l => l.Code == Normalize(code));

    /// <summary>"A · Compact rows (default)", "Classic".</summary>
    public static string Label(CardLayoutInfo layout) =>
        (layout.Letter.Length > 0 ? layout.Letter + " · " : "") + layout.Name + (layout.Code == Default ? " (default)" : "");

    /// <summary>
    /// The layout a page draws. The four layouts are drawn for design A; designs B, C and D keep their own pages,
    /// whatever is chosen.
    /// </summary>
    public static string Effective(string? design, string? setting) =>
        Designs.ButtonsLeft(design) ? Normalize(setting) : Classic;

    /// <summary>
    /// How a list is drawn where it is one card among others (search results, the lists inside an open list):
    /// Two panes and Board change the Tasks page itself, and use the compact row everywhere else.
    /// </summary>
    public static string ListStyle(string? layout) => Normalize(layout) switch
    {
        Classic => Classic,
        Tiles => Tiles,
        _ => Rows,
    };

    /// <summary>How a task is drawn inside a list: Board keeps its small cards for the columns and uses rows inside a list.</summary>
    public static string TaskStyle(string? layout) => Normalize(layout) switch
    {
        Classic => Classic,
        Tiles => Tiles,
        Panes => Panes,
        _ => Rows,
    };

    // ── The date chip of a task: its colour says what the date means ──
    public const string DueOverdue = "OVERDUE", DueToday = "TODAY", DueLater = "LATER", DueNone = "NONE";

    /// <param name="asToday">The card is shown inside Today's Pending, where every card reads today's date (2.38).</param>
    public static string DueTone(long? dueAt, bool done, long now, bool asToday = false, TimeZoneInfo? zone = null)
    {
        if (asToday) return DueToday;
        if (dueAt is not long due || done) return DueNone;
        if (due < now) return DueOverdue;
        return due < Clock.StartOfNextDay(now, zone) ? DueToday : DueLater;
    }

    // ── Progress ──
    /// <summary>The share of a list's tasks that are done, 0 to 1; an empty list is 0.</summary>
    public static double Fraction(int done, int total) => total <= 0 ? 0 : Math.Clamp(done / (double)total, 0, 1);

    /// <summary>"33%". Only a list with every task done reads 100%, and only one with none done reads 0%.</summary>
    public static string Percent(int done, int total)
    {
        if (total <= 0 || done <= 0) return "0%";
        if (done >= total) return "100%";
        return Math.Clamp((int)Math.Round(done * 100.0 / total), 1, 99) + "%";
    }

    // ── Counts as tags (round 9c): what is left to do first, then what is done ──
    public const string NoTasks = "No tasks yet";

    /// <summary>"4 active"; nothing for a list without tasks, which reads <see cref="NoTasks"/> instead.</summary>
    public static string ActiveText(int done, int total) => total <= 0 ? "" : $"{Math.Max(0, total - done)} active";

    /// <summary>"2 done"; nothing while no task is done, so a zero is never shown.</summary>
    public static string DoneText(int done, int total) => total <= 0 || done <= 0 ? "" : $"{Math.Min(done, total)} done";

    // ── The line of facts (round 9c) ──
    /// <summary>
    /// What a line shows in the room it has: the width of the name, whether the progress bar is there, how many tags,
    /// and how much the line is still <paramref name="Short"/> of (the last cell before the tags gives that up).
    /// </summary>
    public sealed record LineFit(double NameWidth, bool Bar, int Tags, double Short = 0);

    /// <summary>The narrowest a name is trimmed to before anything else is cut.</summary>
    public const double MinName = 96;

    /// <summary>A cell with less room than this left steps aside instead of showing a stub.</summary>
    public const double MinCell = 40;

    /// <summary>The narrowest a name is ever drawn, in a card too narrow for anything else.</summary>
    public const double FloorName = 48;

    /// <summary>
    /// A line that is still <paramref name="shortBy"/> too long with its name at <see cref="MinName"/> (see
    /// <see cref="LineFit.Short"/>): the cells give way from the end. A cell is trimmed while at least
    /// <see cref="MinCell"/> of it stays, else it steps aside (width 0, counted by the "+n" tag); what is then still
    /// missing comes off the name, never below <see cref="FloorName"/>.
    /// </summary>
    public static (double Name, double[] Cells) Squeeze(double name, IReadOnlyList<double> cells, double shortBy)
    {
        var kept = cells.ToArray();
        double left = Math.Max(0, shortBy);
        for (int i = kept.Length - 1; i >= 0 && left > 0; i--)
        {
            double full = kept[i];
            if (full <= 0) continue;
            double keep = full - Math.Min(full, left);
            if (keep < Math.Min(full, MinCell)) keep = 0;
            left -= full - keep;
            kept[i] = keep;
        }
        return (Math.Max(Math.Min(name, FloorName), name - Math.Max(0, left)), kept);
    }

    /// <summary>
    /// One line, never two. When the line is short of room the progress bar steps aside first, then the tags fold
    /// from the end into one "+n" tag, and only then is the name trimmed (not below <paramref name="minName"/>).
    /// The cells between the name and the tags (counts, due date, day added) stay; in a line that is still too long
    /// with the name at its least, the last of them is trimmed by <see cref="LineFit.Short"/>.
    /// </summary>
    /// <param name="width">The room the line has; 0 or less while it is not measured yet shows everything.</param>
    /// <param name="name">The width the name column has in this deck.</param>
    /// <param name="cells">The cells that always stay, together.</param>
    /// <param name="bar">The progress bar's cell; 0 when the line has none.</param>
    /// <param name="tags">Each tag's width, in the order drawn.</param>
    /// <param name="more">The width of the "+n" tag.</param>
    public static LineFit Fit(double width, double name, double minName, double cells, double bar, IReadOnlyList<double> tags, double more)
    {
        int n = tags.Count;
        bool hasBar = bar > 0;
        double all = tags.Sum();
        if (!(width > 0) || name + cells + (hasBar ? bar : 0) + all <= width) return new LineFit(name, hasBar, n);
        if (hasBar && name + cells + all <= width) return new LineFit(name, false, n);
        double shown = all;
        for (int keep = n - 1; keep >= 0; keep--)
        {
            shown -= tags[keep];
            if (name + cells + shown + more <= width) return new LineFit(name, false, keep);
        }
        double room = width - cells - (n > 0 ? more : 0);
        double least = Math.Max(Math.Min(minName, name), Math.Min(name, room));
        return new LineFit(least, false, 0, Math.Max(0, least - room));
    }

    /// <summary>"Added Tue, 08 Dec, 19:05" without its time, for the narrow card of a board column: "Added Tue, 08 Dec".</summary>
    public static string AddedDay(string added)
    {
        int cut = added.LastIndexOf(", ", StringComparison.Ordinal);
        return cut > 0 && added.IndexOf(':', cut) > cut ? added[..cut] : added;
    }

    /// <summary>"+2": the tag that stands for the tags that did not fit; pointing at it names them.</summary>
    public static string MoreTags(int folded) => folded > 0 ? "+" + folded : "";

    /// <summary>
    /// The width of a column that lines up down a deck: as wide as its widest value, within limits. A list one
    /// level in starts further right, so its name column is that much narrower and the next column still lines up.
    /// </summary>
    public static double Column(IEnumerable<double> values, double least, double most, double indent = 0)
    {
        double widest = values.DefaultIfEmpty(0).Max();
        return Math.Max(MinName, Math.Clamp(widest, least, Math.Max(least, most)) - Math.Max(0, indent));
    }

    /// <summary>"2 of 6 done · 4 active", or "No tasks yet".</summary>
    public static string Counts(int done, int total) =>
        total <= 0 ? NoTasks : $"{Math.Min(done, total)} of {total} done · {Math.Max(0, total - done)} active";

    // ── Previews: a board column shows its first active tasks ──
    public const int BoardPreview = 5;

    /// <summary>How many of the active tasks a preview shows, and how many are left for "+ n more".</summary>
    public static (int Shown, int More) Preview(int active, int max)
    {
        int shown = Math.Clamp(active, 0, Math.Max(0, max));
        return (shown, Math.Max(0, active - shown));
    }

    /// <summary>The line under a board column's cards: "+ 18 more · 4 done", "+ 3 more", "2 done", or nothing.</summary>
    public static string MoreLabel(int more, int done)
    {
        var parts = new List<string>();
        if (more > 0) parts.Add($"+ {more} more");
        if (done > 0) parts.Add($"{done} done");
        return string.Join(" · ", parts);
    }
}
