namespace Remindly.Core;

/// <summary>Card layouts for the Windows Tasks page, independent of the application-wide design.</summary>
public static class TaskCardLayouts
{
    public const string Classic = "classic";
    public const string Split = "split";
    public const string Gallery = "gallery";
    public const string Compact = "compact";
    public const string Board = "board";

    public static readonly (string Code, string Label, string Hint)[] Choices =
    {
        (Classic, "Classic (default)", "Keep the original list and task views for your app design."),
        (Split, "A · Split view", "Keep your lists beside the tasks in the selected list."),
        (Gallery, "B · Gallery", "Browse coloured list tiles and larger task cards with notes and due dates."),
        (Compact, "C · Compact", "Expand a list in place to scan task rows and use quick actions."),
        (Board, "D · Board", "See tasks from several lists at once, with a column for each list."),
    };

    public static string Normalize(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        Split => Split,
        Gallery => Gallery,
        Compact => Compact,
        Board => Board,
        _ => Classic,
    };
}
