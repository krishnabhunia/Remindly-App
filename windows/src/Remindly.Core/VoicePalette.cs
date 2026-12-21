using System.Text;

namespace Remindly.Core;

/// <summary>What a command in the palette does (design 12.3 A).</summary>
public enum PaletteKind { Done, Today, Move, Delete, Open, Add, Search }

/// <summary>A task the palette can act on: only what it needs to match and say.</summary>
public sealed record PaletteTask(long Id, string Title, bool Done = false);

/// <summary>
/// One command offered in the palette: "<b>Done</b> · Pay electricity bill". <see cref="Verb"/> is said in bold,
/// <see cref="Target"/> after it. A task command has <see cref="TaskId"/>, Open has <see cref="ListId"/>, Add and
/// Search have <see cref="Text"/> (and Add a <see cref="ListId"/> when a list was named).
/// </summary>
public sealed record PaletteCommand(PaletteKind Kind, string Verb, string Target, double Score, long? TaskId = null,
    long? ListId = null, string? Text = null, string? ListName = null);

/// <summary>
/// Design 12.3 A (approved 21 Dec 2026): the command palette. What was said, or typed, is matched against the
/// command words and against the user's own task and list names, and the closest commands are offered. Nothing
/// runs on a guess: the user picks one. Misheard words still find their command ("dun" → Done, "pay electric bill"
/// → Pay electricity bill). Pure logic, so it is tested without a microphone. Nothing here is saved.
/// </summary>
public static class VoicePalette
{
    /// <summary>How many commands the palette offers at most.</summary>
    public const int Shown = 3;

    public const string Hint = "Say “one”, press 1–3 (Alt+1–3 while typing), click, or Enter for the first · Esc closes · type to fix a word";
    public const string Empty = "Say or type a command: Done, Move to today, Move, Delete, Open, Add or Search, and a task or list name.";

    private static readonly (PaletteKind Kind, string Verb, string[] Says)[] Commands =
    {
        (PaletteKind.Done, "Done", new[] { "done", "mark done", "mark as done", "complete", "finish", "finished", "tick" }),
        (PaletteKind.Today, "Move to today", new[] { "move to today", "today", "do today", "for today" }),
        (PaletteKind.Move, "Move to another list", new[] { "move to list", "move to another list", "move" }),
        (PaletteKind.Delete, "Delete", new[] { "delete", "remove", "bin", "throw away" }),
        (PaletteKind.Open, "Open list", new[] { "open list", "open", "show list", "show", "go to" }),
        (PaletteKind.Add, "Add", new[] { "add a new task", "add a task", "add task", "add new task", "new task", "create a task", "create task", "remind me to", "add", "create" }),
        (PaletteKind.Search, "Search", new[] { "search for", "search", "look for", "find" }),
    };

    /// <summary>Every command word, for the speech recogniser to listen for first.</summary>
    public static IReadOnlyList<string> CommandWords { get; } = Commands.SelectMany(c => c.Says).Distinct().ToList();

    /// <summary>The words that pick a command by its place: "one", "two", "three" and their like.</summary>
    public static IReadOnlyList<string> ChoiceWords { get; } = new[] { "one", "two", "three", "first", "second", "third", "number one", "number two", "number three", "cancel" };

    /// <summary>The closest commands for what was said or typed, best first; empty when nothing was said.</summary>
    public static IReadOnlyList<PaletteCommand> Suggest(string? said, IEnumerable<TaskList>? lists, IEnumerable<PaletteTask>? tasks, int max = Shown)
    {
        var words = Words(said);
        if (words.Count == 0) return Array.Empty<PaletteCommand>();
        // Matching uses the lower-case words; what Add and Search keep is the text as said or typed after the command
        // words, so "add Email Alice@example.com at 10:30" keeps its capitals and punctuation.
        var starts = WordStarts(said);
        string AsSaid(List<string> target) => said!.Substring(starts[words.Count - target.Count]).Trim();
        var liveLists = TaskLists.Live(lists).ToList();
        var openable = liveLists.Select(l => (Id: l.Id, l.Name))
            .Append((TaskLists.UngroupedId, TaskLists.UngroupedName)).ToList();
        var allTasks = (tasks ?? Enumerable.Empty<PaletteTask>()).Where(t => !string.IsNullOrWhiteSpace(t.Title)).ToList();

        var found = new List<PaletteCommand>();
        foreach (var (kind, verb, says) in Commands)
        {
            // How well the start of the sentence matches this command's words, and what is left after them.
            var (verbScore, rest) = BestVerb(words, says);
            bool named = verbScore >= 0.6;
            // Without a command word the whole sentence is the name: the command is then only a guess, scored low.
            var target = named ? rest : words;
            double weight = named ? verbScore : 0;
            switch (kind)
            {
                case PaletteKind.Done or PaletteKind.Today or PaletteKind.Move or PaletteKind.Delete:
                    if (target.Count == 0) break;
                    foreach (var task in allTasks.Where(t => !(t.Done && kind is PaletteKind.Done or PaletteKind.Today)))
                    {
                        double match = NameMatch(target, task.Title);
                        if (match < 0.45) continue;
                        found.Add(new PaletteCommand(kind, verb, task.Title, 0.4 * weight + 0.6 * match, TaskId: task.Id));
                    }
                    break;
                case PaletteKind.Open:
                    if (target.Count == 0) break;
                    var listWords = named ? target : StripListWords(target);
                    foreach (var (id, name) in openable)
                    {
                        double match = Math.Max(NameMatch(listWords, name), NameMatch(StripListWords(listWords), name));
                        if (match < 0.45) continue;
                        found.Add(new PaletteCommand(kind, verb, name, 0.4 * weight + 0.6 * match, ListId: id == TaskLists.UngroupedId ? null : id));
                    }
                    break;
                case PaletteKind.Add:
                {
                    if (target.Count == 0) break;
                    var add = VoiceCommands.Parse(AsSaid(target), VoiceMode.Add, lists);
                    if (add.Kind != VoiceKind.Add) break;
                    string where = add.ListName is { } listName ? " → " + listName : "";
                    found.Add(new PaletteCommand(kind, verb, add.Text + where, named ? 0.4 * weight + 0.45 : 0.3,
                        ListId: add.ListId, Text: add.Text, ListName: add.ListName));
                    break;
                }
                case PaletteKind.Search:
                {
                    if (target.Count == 0) break;
                    string query = AsSaid(target);
                    found.Add(new PaletteCommand(kind, verb, "“" + query + "”", named ? 0.4 * weight + 0.42 : 0.28, Text: query));
                    break;
                }
            }
        }
        // Best first; the same command on the same task once. A tie keeps the order of the commands above.
        return found.Select((c, i) => (c, i)).OrderByDescending(p => Math.Round(p.c.Score, 4)).ThenBy(p => p.i).Select(p => p.c)
            .DistinctBy(c => (c.Kind, c.TaskId, c.ListId, c.Text)).Take(Math.Max(0, max)).ToList();
    }

    /// <summary>"one", "2", "the third" → its place in the palette (0, 1, 2); "cancel" → -1; anything else → null.</summary>
    public static int? Choice(string? said)
    {
        var words = Words(said).Where(w => w is not ("the" or "number" or "option")).ToList();
        if (words.Count != 1) return null;
        return words[0] switch
        {
            "one" or "1" or "first" or "won" => 0,
            "two" or "2" or "second" or "to" or "too" => 1,
            "three" or "3" or "third" or "tree" => 2,
            "cancel" or "close" or "stop" => -1,
            _ => null,
        };
    }

    // ───────────── Matching ─────────────

    private static (double Score, List<string> After) BestVerb(List<string> words, string[] says)
    {
        double best = 0;
        var rest = words;
        foreach (var say in says)
        {
            var parts = say.Split(' ');
            if (parts.Length > words.Count) continue;
            double score = 0;
            for (int i = 0; i < parts.Length; i++) score += WordMatch(words[i], parts[i]);
            score /= parts.Length;
            // A longer command phrase that matches as well wins ("move to today" over "move").
            if (score > best + 1e-9 || (Math.Abs(score - best) < 1e-9 && parts.Length > words.Count - rest.Count))
            {
                best = score;
                rest = words.Skip(parts.Length).ToList();
            }
        }
        return (best, rest);
    }

    /// <summary>
    /// How well the words said match a name, 0 to 1: each word of the name is looked for among the words said and
    /// each word said among the name's, and the two are averaged — so a short name inside a long sentence, or a long
    /// name said in part, both score below a full match.
    /// </summary>
    public static double NameMatch(IReadOnlyList<string> said, string name)
    {
        var nameWords = Words(name);
        if (said.Count == 0 || nameWords.Count == 0) return 0;
        double Cover(IReadOnlyList<string> from, IReadOnlyList<string> within) =>
            from.Average(w => within.Max(o => WordMatch(w, o)));
        double score = (Cover(nameWords, said) + Cover(said, nameWords)) / 2;
        // Small words ("the", "a") count for nothing on their own.
        return Math.Clamp(score, 0, 1);
    }

    /// <summary>
    /// Two words, 0 to 1: the same word 1; a misheard one by how few letters differ ("electric" / "electricity") or by
    /// sounding alike ("dun" / "done": the same consonants in the same order).
    /// </summary>
    public static double WordMatch(string a, string b)
    {
        if (a == b) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;
        int distance = Distance(a, b);
        double letters = 1 - (double)distance / Math.Max(a.Length, b.Length);
        // A word said in part ("electric" for "electricity") still counts well.
        if (a.Length >= 4 && b.Length >= 4 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)))
            letters = Math.Max(letters, 0.8);
        double sound = a[0] == b[0] && Skeleton(a) == Skeleton(b) && Skeleton(a).Length >= 2 ? 0.85 : 0;
        double score = Math.Max(letters, sound);
        return score < 0.5 ? 0 : score;
    }

    /// <summary>The consonants of a word, doubled ones once: "done" and "dun" are both "dn".</summary>
    private static string Skeleton(string word)
    {
        var b = new StringBuilder(word.Length);
        foreach (var c in word)
        {
            if ("aeiouyhw".Contains(c) || !char.IsLetter(c)) continue;
            if (b.Length > 0 && b[^1] == c) continue;
            b.Append(c);
        }
        return b.ToString();
    }

    private static int Distance(string a, string b)
    {
        var row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) row[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int previous = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int kept = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = kept;
            }
        }
        return row[b.Length];
    }

    private static List<string> StripListWords(List<string> words)
    {
        var kept = words.ToList();
        while (kept.Count > 1 && kept[0] is "the" or "my" or "list") kept.RemoveAt(0);
        if (kept.Count > 1 && kept[^1] == "list") kept.RemoveAt(kept.Count - 1);
        return kept;
    }

    /// <summary>Where each of <see cref="Words"/> starts in the text, so the text after a word can be kept as it was.</summary>
    private static List<int> WordStarts(string? text)
    {
        var starts = new List<int>();
        bool inWord = false;
        string t = text ?? "";
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (char.IsLetterOrDigit(c)) { if (!inWord) { starts.Add(i); inWord = true; } }
            else if (c is '\'' or '’') continue;
            else inWord = false;
        }
        return starts;
    }

    /// <summary>Lower-case words of letters and digits: "Today's Pending!" → todays, pending.</summary>
    public static List<string> Words(string? text)
    {
        var words = new List<string>();
        var b = new StringBuilder();
        foreach (var c in text ?? "")
        {
            if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
            else if (c is '\'' or '’') continue;
            else if (b.Length > 0) { words.Add(b.ToString()); b.Clear(); }
        }
        if (b.Length > 0) words.Add(b.ToString());
        return words;
    }
}
