using System.Text;

namespace Remindly.Core;

/// <summary>What a spoken sentence asks for (issue #51, part 1: voice add and voice search).</summary>
public enum VoiceKind { Add, Search, Unknown }

/// <summary>
/// Which microphone was used: the Voice button (and Ctrl+Space) takes a command ("Add …", "Search …"); the mic beside
/// quick add takes a task, so "add" is optional; the mic beside the search box takes words to search for.
/// </summary>
public enum VoiceMode { Command, Add, Search }

/// <summary>
/// A spoken sentence turned into one action. <see cref="Text"/> is the task title or the search words.
/// <see cref="ListId"/> is the task list named in the sentence, if any; with no list named the task goes where quick add
/// puts it (the open list, else Today's Pending). <see cref="ListName"/> is set whenever a list was named.
/// </summary>
public sealed record VoiceCommand(VoiceKind Kind, string Heard, string Text, long? ListId = null, string? ListName = null);

/// <summary>
/// Turns what speech recognition heard into a command. Nothing here is saved: the sentence lives only as long as the
/// voice bar shows it. Pure logic so it is tested without a microphone.
/// </summary>
public static class VoiceCommands
{
    // Longest first, so "add a task" wins over "add".
    private static readonly string[] AddVerbs = { "add a new task", "add a task", "add task", "add new task", "new task", "create a task", "create task", "remind me to", "add" };
    private static readonly string[] SearchVerbs = { "search for", "search", "look for", "find" };
    private static readonly string[] ListJoiners = { " to ", " in ", " into ", " on " };

    public const string Help = "Say “Add” and a task, for example “Add pay rent to Home”, or “Search” and a word.";

    public static VoiceCommand Parse(string? heard, VoiceMode mode, IEnumerable<TaskList>? lists)
    {
        var said = Clean(heard);
        if (said.Length == 0) return new VoiceCommand(VoiceKind.Unknown, "", "");

        var addRest = StripVerb(said, AddVerbs);
        var searchRest = StripVerb(said, SearchVerbs);
        var kind = mode switch
        {
            VoiceMode.Add => VoiceKind.Add,
            VoiceMode.Search => VoiceKind.Search,
            _ => addRest != null ? VoiceKind.Add : searchRest != null ? VoiceKind.Search : VoiceKind.Unknown,
        };
        if (kind == VoiceKind.Unknown) return new VoiceCommand(VoiceKind.Unknown, said, "");

        if (kind == VoiceKind.Search)
        {
            var query = Clean(searchRest ?? said);
            return new VoiceCommand(query.Length == 0 ? VoiceKind.Unknown : VoiceKind.Search, said, query);
        }

        return AddTask(said, addRest ?? said, lists);
    }

    /// <summary>
    /// A task to add from words that are already the task (the command palette has taken "add" off itself):
    /// only a list named at the end ("… to Home") is taken off, so "Add salt" stays "Add salt".
    /// </summary>
    public static VoiceCommand ParseTask(string? text, IEnumerable<TaskList>? lists)
    {
        var said = Clean(text);
        return said.Length == 0 ? new VoiceCommand(VoiceKind.Unknown, "", "") : AddTask(said, said, lists);
    }

    private static VoiceCommand AddTask(string said, string words, IEnumerable<TaskList>? lists)
    {
        var title = Clean(words);
        var (cut, listId, listName) = SplitList(title, lists);
        title = Capitalise(Clean(cut));
        return title.Length == 0
            ? new VoiceCommand(VoiceKind.Unknown, said, "")
            : new VoiceCommand(VoiceKind.Add, said, title, listId, listName);
    }

    /// <summary>The line the voice bar shows before anything runs.</summary>
    /// <param name="defaultList">Where a task goes when no list was named: the open list, else Today's Pending.</param>
    public static string Preview(VoiceCommand command, string defaultList) => command.Kind switch
    {
        VoiceKind.Add => $"Will add “{command.Text}” to {command.ListName ?? defaultList}.",
        VoiceKind.Search => $"Searching for “{command.Text}”.",
        _ => command.Heard.Length == 0 ? "Nothing was heard. " + Help : "That isn't a command I know yet. " + Help,
    };

    /// <summary>
    /// The speech recogniser to use, from the cultures installed on this PC: English (India) first, then other English
    /// (British before American, which is closer to Indian spelling), then whatever is installed. Null = none.
    /// </summary>
    public static string? PickCulture(IEnumerable<string>? installed)
    {
        var all = (installed ?? Array.Empty<string>()).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        string? Find(Func<string, bool> test) => all.FirstOrDefault(test);
        return Find(c => c.Equals("en-IN", StringComparison.OrdinalIgnoreCase))
            ?? Find(c => c.Equals("en-GB", StringComparison.OrdinalIgnoreCase))
            ?? Find(c => c.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault();
    }

    private static (string Title, long? ListId, string? ListName) SplitList(string title, IEnumerable<TaskList>? lists)
    {
        var live = TaskLists.Live(lists);
        var lower = title.ToLowerInvariant();
        // Try the last joiner first: "add go to the bank to Errands" → "Go to the bank" in Errands.
        var cuts = ListJoiners.SelectMany(j => AllIndexes(lower, j).Select(i => (Index: i, Length: j.Length)))
            .OrderByDescending(c => c.Index);
        foreach (var (index, length) in cuts)
        {
            var left = title[..index];
            if (Key(left).Length == 0) continue;
            var said = title[(index + length)..];
            // The name exactly as said first ("My Work" is a list name), then without "the / my / list".
            foreach (var name in new[] { Key(said), Key(StripListWords(said)) }.Where(n => n.Length > 0).Distinct())
            {
                var match = live.FirstOrDefault(l => Key(l.Name) == name);
                if (match != null) return (left, match.Id, match.Name);
                if (name == Key(TaskLists.PendingName)) return (left, null, TaskLists.PendingName);
            }
        }
        return (title, null, null);
    }

    private static IEnumerable<int> AllIndexes(string text, string part)
    {
        for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + 1, StringComparison.Ordinal))
            yield return i;
    }

    private static string StripListWords(string name)
    {
        var words = Clean(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && words[0].ToLowerInvariant() is "the" or "my" or "list") words.RemoveAt(0);
        if (words.Count > 1 && words[^1].ToLowerInvariant() == "list") words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    private static string? StripVerb(string said, string[] verbs)
    {
        foreach (var verb in verbs)
        {
            if (said.Equals(verb, StringComparison.OrdinalIgnoreCase)) return "";
            if (said.StartsWith(verb + " ", StringComparison.OrdinalIgnoreCase)) return said[(verb.Length + 1)..];
        }
        return null;
    }

    /// <summary>Letters and digits only, lower case: "Today's Pending" and "todays pending" are the same list.</summary>
    private static string Key(string text)
    {
        var b = new StringBuilder(text.Length);
        foreach (var c in text) if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }

    private static string Clean(string? text)
    {
        var words = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words).Trim().TrimEnd('.', '!', '?', ',', ';', ':').Trim();
    }

    private static string Capitalise(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.InvariantCulture) + text[1..];
}
