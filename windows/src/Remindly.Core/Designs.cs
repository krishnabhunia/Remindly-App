namespace Remindly.Core;

/// <summary>One of the desktop looks offered in Settings → Appearance.</summary>
public sealed record DesignInfo(string Code, string Letter, string Name, string Summary);

/// <summary>
/// The desktop app's designs (Windows; macOS when its app exists). The choice is stored in the Windows-only part of
/// <see cref="AppSettings"/>, is never adopted from an imported backup, and Android ignores it.
/// </summary>
public static class Designs
{
    public const string Fluent = "FLUENT";
    public const string Board = "BOARD";
    public const string Command = "COMMAND";
    public const string Hub = "HUB";

    /// <summary>Design A is the default.</summary>
    public const string Default = Fluent;

    public static readonly IReadOnlyList<DesignInfo> All = new[]
    {
        new DesignInfo(Fluent, "A", "Fluent", "Windows 11 look: a left menu and your list, with every button lined up on the left."),
        new DesignInfo(Board, "B", "Day Board", "Columns for Overdue, Today, Tomorrow and Later. In Shop mode your lists sit side by side."),
        new DesignInfo(Command, "C", "Command Dark", "Dark and dense: table rows, quick views and a Ctrl+K command bar."),
        new DesignInfo(Hub, "D", "Today Hub", "A home screen of tiles: due today, call-backs, the week, learning and shopping."),
    };

    public static string Normalize(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        return All.Any(d => d.Code == c) ? c : Default;
    }

    /// <summary>
    /// Round 3 (approved 12 Dec 2026): buttons, Undo and row actions line up on the left. Drawn for design A first;
    /// B, C and D keep their layout until their own drawings are approved.
    /// </summary>
    public static bool ButtonsLeft(string? code) => Normalize(code) == Fluent;

    /// <summary>
    /// Round 3, step 5: the new navigation, with the Bin and About as their own pages beside Settings and the
    /// account card at the bottom of the menu. Drawn for design A first; B, C and D keep both inside Settings.
    /// </summary>
    public static bool OwnPages(string? code) => Normalize(code) == Fluent;

    /// <summary>
    /// Round 3, step 6: Settings in tabs with a search, the buttons side, text styles and the text size for the
    /// whole app. Drawn for design A first; B, C and D keep their one-page Settings and their own type.
    /// </summary>
    public static bool TextStyles(string? code) => Normalize(code) == Fluent;

    public static DesignInfo Info(string? code)
    {
        var c = Normalize(code);
        return All.First(d => d.Code == c);
    }
}
