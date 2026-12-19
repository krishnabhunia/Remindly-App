namespace Remindly.Core;

/// <summary>One way to draw the list cards and task cards of the Tasks page.</summary>
public sealed record CardLayoutInfo(string Code, string Letter, string Name, string Blurb);

/// <summary>
/// Round 9 (approved 20 Dec 2026, "implement everything with options in settings"): four layouts for the list
/// cards and task cards of the Tasks page in design A, and the cards of 2.45 as "Classic". Pure rules; the Windows
/// app draws them. The choice is this PC's own: never published to the phone and kept on import.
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
        new CardLayoutInfo(Rows, "A", "Compact rows", "One slim row per list and per task. Most on one screen, least mouse travel."),
        new CardLayoutInfo(Tiles, "B", "Tiles", "A grid of tiles: a progress ring and the next pending tasks on every list."),
        new CardLayoutInfo(Panes, "C", "Two panes", "Your lists stay on the left; the open list shows on the right."),
        new CardLayoutInfo(Board, "D", "Board", "Every list is a column with its tasks as small cards."),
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

    /// <summary>"2 of 6 done · 4 active", or "No tasks yet".</summary>
    public static string Counts(int done, int total) =>
        total <= 0 ? "No tasks yet" : $"{Math.Min(done, total)} of {total} done · {Math.Max(0, total - done)} active";

    // ── Previews: a tile names its next pending tasks, a board column shows its first ones ──
    public const int TilePreview = 2, BoardPreview = 5;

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
