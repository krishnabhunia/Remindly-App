namespace Remindly.Core;

/// <summary>One line of the keyboard shortcut sheet: the keys, and what they do.</summary>
public sealed record ShortcutInfo(string Keys, string What);

/// <summary>
/// Design 12.3 C (approved 21 Dec 2026, together with the command palette of 12.3 A): every task command has a key.
/// A single letter acts on the selected task cards, or on the card the keyboard is on when none is selected; it is
/// never taken while typing in a box. Press ? for the sheet. Pure rules; the Windows app draws them.
/// </summary>
public static class TaskShortcuts
{
    public static readonly IReadOnlyList<ShortcutInfo> Sheet = new[]
    {
        new ShortcutInfo("D", "Done"),
        new ShortcutInfo("T", "Move to today"),
        new ShortcutInfo("M", "Move to another list"),
        new ShortcutInfo("Del", "Delete (to the Bin)"),
        new ShortcutInfo("N", "New task (the Add a task box)"),
        new ShortcutInfo("Ctrl+F", "Search"),
        new ShortcutInfo("Ctrl+Z", "Undo"),
        new ShortcutInfo("Ctrl+Space", "Command palette — say or type a command"),
        new ShortcutInfo("Ctrl+A", "Select every task card"),
        new ShortcutInfo("Esc", "Clear the selection, close, or go back"),
        new ShortcutInfo("?", "This sheet"),
    };

    public const string Title = "Keyboard shortcuts";
    public const string About = "D, T, M and Del act on the selected task cards, or on the card the keyboard is on (Tab to it).";

    /// <summary>The selection action a single key stands for, or null: D Done, T Move to today, M Move, Del Delete.</summary>
    public static string? ActionFor(string key) => key.ToUpperInvariant() switch
    {
        "D" => CardSelection.Done,
        "T" => CardSelection.Today,
        "M" => CardSelection.Move,
        "DELETE" or "DEL" => CardSelection.Delete,
        _ => null,
    };
}
