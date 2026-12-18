using System.Text;
using System.Text.RegularExpressions;

namespace Remindly.Core;

/// <summary>A null replacement is an unknown word. Positions always refer to the original, unmodified text.</summary>
public sealed record WordEdit(int Start, string Original, string? Replacement);

public static class TextCorrections
{
    // Auto-apply only common, unambiguous errors. Other words get the Windows offline spelling check
    // and a choice, never a guess at a replacement for somebody's name.
    private static readonly Dictionary<string, string> Typos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["teh"]="the", ["hte"]="the", ["thier"]="their", ["adn"]="and", ["taht"]="that",
        ["recieve"]="receive", ["recieved"]="received", ["reciept"]="receipt", ["adress"]="address",
        ["tomorow"]="tomorrow", ["tommorow"]="tomorrow", ["tommorrow"]="tomorrow", ["tody"]="today",
        ["rember"]="remember", ["rememeber"]="remember", ["reminedr"]="reminder", ["calender"]="calendar",
        ["meetiing"]="meeting", ["metting"]="meeting", ["appoinment"]="appointment", ["apointment"]="appointment",
        ["shoping"]="shopping", ["grocceries"]="groceries", ["grocerries"]="groceries", ["delievery"]="delivery",
        ["plese"]="please", ["pleae"]="please", ["becuase"]="because", ["becasue"]="because", ["alot"]="a lot",
        ["seperate"]="separate", ["occured"]="occurred", ["definately"]="definitely", ["untill"]="until",
        ["woudl"]="would", ["shoudl"]="should", ["coudl"]="could", ["wiht"]="with", ["wierd"]="weird",
        ["freind"]="friend", ["buisness"]="business", ["restaraunt"]="restaurant", ["taks"]="task",
        ["chekc"]="check", ["bdayy"]="birthday", ["docuemnt"]="document", ["offcie"]="office", ["wrok"]="work"
    };
    private static readonly Regex Tokens = new(@"\S+", RegexOptions.NonBacktracking);
    private static readonly char[] Punctuation = ".,!?;:()[]{}\"“”‘’'".ToCharArray();

    /// <summary>Pass only editable content, never a command, query or existing target. A whole token
    /// must be a word, so a URL, e-mail, path, ID or code is left untouched.</summary>
    public static List<WordEdit> Review(string text, AppSettings settings, Func<string, string[]?>? spelling = null,
        int completedFrom = 0)
    {
        var edits = new List<WordEdit>();
        if (!settings.CorrectSpelling && !settings.CorrectGrammar) return edits;
        var protectedWords = settings.PersonalDictionary.Where(w => !w.Removed)
            .Select(w => w.Word.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string previous = "";
        int previousStart = 0;
        foreach (Match token in Tokens.Matches(text))
        {
            string raw = token.Value;
            string word = raw.Trim(Punctuation);
            if (!PersonalDictionary.Valid(word) || word.Skip(1).Any(char.IsUpper) ||
                protectedWords.Contains(word.Normalize()))
            {
                previous = "";
                continue;
            }
            int start = token.Index + raw.IndexOf(word, StringComparison.Ordinal);
            if (token.Index + token.Length > completedFrom)
            {
                string? fix = null;
                if (settings.CorrectGrammar && start == token.Index && previous.Length > 0 &&
                    text.AsSpan(previousStart + previous.Length, start - previousStart - previous.Length).Trim().IsEmpty)
                {
                    string prior = previous.ToLowerInvariant(), current = word.ToLowerInvariant();
                    if (prior is "a" or "an" && Article(current) is string article && article != prior)
                        edits.Add(new(previousStart, previous, MatchCase(previous, article)));
                    fix = (prior, current) switch
                    {
                        ("i", "is" or "are") => "am",
                        ("we" or "they" or "you", "is") => "are",
                        ("he" or "she" or "it", "are") => "is",
                        ("he" or "she" or "it", "have") => "has",
                        _ => null
                    };
                }
                if (fix == null && settings.CorrectSpelling) Typos.TryGetValue(word, out fix);
                if (fix != null) edits.Add(new(start, word, MatchCase(word, fix)));
                else if (settings.CorrectSpelling && word.Length > 2 && spelling?.Invoke(word) is { } suggestions)
                    edits.Add(new(start, word, LikelyTypo(word, suggestions)));
            }
            previous = raw == word ? word : "";
            previousStart = start;
        }
        return edits;
    }

    // When Windows offers exactly one spelling, accept a swapped pair or accidental double key.
    // Proper names and all less certain cases still offer Add to dictionary / Ignore.
    private static string? LikelyTypo(string word, string[] suggestions)
    {
        if (word.Length < 5 || suggestions.Length != 1 || !word.All(char.IsLower)) return null;
        string fix = suggestions[0];
        if (!fix.All(char.IsLower)) return null;
        for (int i = 1; i < word.Length; ++i)
        {
            if (word[i - 1] == word[i] && fix == word.Remove(i, 1)) return fix;
            if (word.Length == fix.Length && word[i - 1] != word[i] &&
                fix == word[..(i - 1)] + word[i] + word[i - 1] + word[(i + 1)..]) return fix;
        }
        return null;
    }

    private static string? Article(string word)
    {
        if (word.Length <= 1) return null;
        if (word.StartsWith("hour", StringComparison.Ordinal) || word.StartsWith("honest", StringComparison.Ordinal)) return "an";
        if (word.StartsWith("uni", StringComparison.Ordinal) || word.StartsWith("eu", StringComparison.Ordinal) ||
            word.StartsWith("use", StringComparison.Ordinal) || word.StartsWith("one", StringComparison.Ordinal)) return null;
        return "aeiou".Contains(word[0]) ? "an" : "a";
    }

    private static string MatchCase(string word, string fix) =>
        char.IsUpper(word[0]) ? char.ToUpperInvariant(fix[0]) + fix[1..] : fix;

    public static string Apply(string original, IReadOnlyList<WordEdit> edits)
    {
        var text = new StringBuilder(original);
        foreach (var edit in edits.Reverse())
            if (edit.Replacement != null)
                text.Remove(edit.Start, edit.Original.Length).Insert(edit.Start, edit.Replacement);
        return text.ToString();
    }
}
