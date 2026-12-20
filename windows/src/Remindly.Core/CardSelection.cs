namespace Remindly.Core;

/// <summary>
/// Round 9c (approved 20 Dec 2026): Done has its own icon on a task card, so the card's box selects it. Several
/// cards can be ticked and acted on together from the line above the cards. Pure rules; the Windows app draws them.
/// </summary>
public static class CardSelection
{
    public const string Done = "DONE", Active = "ACTIVE", Today = "TODAY", ToPending = "TOPENDING", Move = "MOVE", Delete = "DELETE";

    public const string Hint = "Tick a card’s box to select it · Shift+click takes a range · Ctrl+A takes all · Esc clears";

    /// <summary>A click on a card's box: in if it was out, out if it was in.</summary>
    public static HashSet<long> Toggle(IEnumerable<long> picked, long id)
    {
        var set = new HashSet<long>(picked);
        if (!set.Remove(id)) set.Add(id);
        return set;
    }

    /// <summary>
    /// Shift+click: every card from the last one clicked to this one, in the order shown, is selected as well.
    /// Without a last one on the page it is a plain click.
    /// </summary>
    public static HashSet<long> Range(IEnumerable<long> picked, IReadOnlyList<long> shown, long? anchor, long id)
    {
        int to = IndexOf(shown, id), from = anchor is long a ? IndexOf(shown, a) : -1;
        if (to < 0 || from < 0) return Toggle(picked, id);
        var set = new HashSet<long>(picked);
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) set.Add(shown[i]);
        return set;
    }

    /// <summary>Only what the page shows stays selected, so an action never reaches a task that is out of sight.</summary>
    public static HashSet<long> Prune(IEnumerable<long> picked, IEnumerable<long> shown)
    {
        var set = new HashSet<long>(picked);
        set.IntersectWith(shown);
        return set;
    }

    /// <summary>The box above the cards: ticked when every card is selected, empty when none is, in between otherwise (null).</summary>
    public static bool? AllState(int picked, int shown) => picked <= 0 || shown <= 0 ? false : picked >= shown ? true : null;

    /// <summary>The box above the cards (and Ctrl+A): everything, or nothing when everything was selected already.</summary>
    public static HashSet<long> ToggleAll(IEnumerable<long> picked, IReadOnlyCollection<long> shown) =>
        shown.Count > 0 && shown.All(new HashSet<long>(picked).Contains) ? new HashSet<long>() : new HashSet<long>(shown);

    /// <summary>
    /// The words on the line above the cards: "4 active tasks" with nothing selected, "2 selected", and
    /// "Moving 2 tasks to Done" while Done counts down for the selected ones.
    /// </summary>
    /// <param name="kind">"active", "done", or nothing where both are shown (a search, the board).</param>
    public static string Text(int picked, int shown, string? kind = null, int moving = 0)
    {
        if (moving > 0) return $"Moving {Tasks(moving)} to Done";
        if (picked > 0) return $"{picked} selected";
        string words = string.IsNullOrWhiteSpace(kind) ? "" : kind!.Trim() + " ";
        return shown == 1 ? $"1 {words}task" : $"{Math.Max(0, shown)} {words}tasks";
    }

    /// <summary>
    /// The icons for the selected tasks, left to right. Done while one of them is active, else Back to Active;
    /// Move to today for active ones; Copy to Today's Pending while one of them is not there yet; Delete last.
    /// </summary>
    public static IReadOnlyList<string> Actions(int active, int done, int notInPending)
    {
        var actions = new List<string>();
        if (active <= 0 && done <= 0) return actions;
        actions.Add(active > 0 ? Done : Active);
        if (active > 0) actions.Add(Today);
        if (notInPending > 0) actions.Add(ToPending);
        actions.Add(Move);
        actions.Add(Delete);
        return actions;
    }

    /// <summary>What the bar at the bottom says after an action on several tasks.</summary>
    public static string Result(string action, int count) => action switch
    {
        Done => $"{Tasks(count)} done",
        Active => $"{Tasks(count)} back to Active",
        Today => $"{Tasks(count)} moved to today",
        ToPending => $"{Tasks(count)} copied to {TaskLists.PendingName} as references",
        Move => $"{Tasks(count)} moved",
        Delete => $"{Tasks(count)} moved to the Bin",
        _ => "",
    };

    /// <summary>"1 task", "3 tasks".</summary>
    public static string Tasks(int count) => count == 1 ? "1 task" : $"{Math.Max(0, count)} tasks";

    private static int IndexOf(IReadOnlyList<long> list, long id)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == id) return i;
        return -1;
    }
}
