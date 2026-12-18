using System.Text;
using System.Text.RegularExpressions;

namespace Remindly.Core;

public sealed record VoiceTypingOptions
{
    public bool VoiceEnabled { get; init; } = true;
    public int UndoSeconds { get; init; } = 10;
    public string PopupCorner { get; init; } = "Bottom left";
    public bool AutoCorrect { get; init; } = true;
    public bool SimpleGrammar { get; init; } = true;
    public List<string> Dictionary { get; init; } = new();

    public VoiceTypingOptions Clean() => this with
    {
        UndoSeconds = VoicePolicy.Duration(UndoSeconds), PopupCorner = VoicePolicy.Corner(PopupCorner),
        Dictionary = PersonalWords.Clean(Dictionary).Take(5000).ToList(),
    };
}

public static class PersonalWords
{
    private static readonly Regex Word = new(@"^[\p{L}\p{M}][\p{L}\p{M}\p{Nd}'’\-]{0,63}$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static string? Normalize(string? word)
    {
        var text = (word ?? "").Trim();
        if (text.Length == 0 || text.Length > 64 || !Word.IsMatch(text)) return null;
        return text.Normalize(NormalizationForm.FormC);
    }

    public static IEnumerable<string> Clean(IEnumerable<string>? words) =>
        (words ?? Array.Empty<string>()).Select(Normalize).Where(w => w != null).Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(w => w, StringComparer.OrdinalIgnoreCase);

    public static bool Contains(IEnumerable<string>? words, string word) =>
        Clean(words).Contains(word.Normalize(NormalizationForm.FormC), StringComparer.OrdinalIgnoreCase);
}

public sealed record TypingEdit(int Start, string Before, string After);
public sealed record TypingResult(string Before, string After, IReadOnlyList<TypingEdit> Edits)
{
    public bool Changed => Before != After;
}

/// <summary>
/// Deliberately conservative offline corrections, not a cloud grammar service. Unknown words are not guessed.
/// The UI can offer the operating system's spelling suggestions or add/ignore an unknown word. Personal words
/// and session-ignored words are checked before either spelling or grammar rules, including case variants.
/// </summary>
public static class TypingCorrections
{
    private static readonly Regex Tokens = new(@"[\p{L}\p{M}][\p{L}\p{M}\p{Nd}'’\-]*",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Dictionary<string, string> Spelling = new(StringComparer.OrdinalIgnoreCase)
    {
        ["teh"] = "the", ["adn"] = "and", ["recieve"] = "receive", ["recieved"] = "received",
        ["reciept"] = "receipt", ["seperate"] = "separate", ["definately"] = "definitely",
        ["occured"] = "occurred", ["occurence"] = "occurrence", ["accomodate"] = "accommodate",
        ["tommorow"] = "tomorrow", ["tomorow"] = "tomorrow", ["tommorrow"] = "tomorrow",
        ["yestarday"] = "yesterday", ["becuase"] = "because", ["beacuse"] = "because",
        ["rember"] = "remember", ["remeber"] = "remember", ["calender"] = "calendar",
        ["apointment"] = "appointment", ["appointement"] = "appointment", ["meetng"] = "meeting",
        ["grocceries"] = "groceries", ["grocerries"] = "groceries", ["adress"] = "address",
        ["wierd"] = "weird", ["writting"] = "writing", ["taks"] = "task", ["thier"] = "their",
    };
    private static readonly Dictionary<string, string> Grammar = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dont"] = "don't", ["doesnt"] = "doesn't", ["didnt"] = "didn't", ["isnt"] = "isn't",
        ["arent"] = "aren't", ["wasnt"] = "wasn't", ["werent"] = "weren't", ["havent"] = "haven't",
        ["hasnt"] = "hasn't", ["couldnt"] = "couldn't", ["wouldnt"] = "wouldn't", ["shouldnt"] = "shouldn't",
    };

    public static TypingResult Correct(string? input, VoiceTypingOptions options, IEnumerable<string>? ignored = null)
    {
        var text = input ?? "";
        if (text.Length == 0 || text.Length > 32768 || (!options.AutoCorrect && !options.SimpleGrammar))
            return new TypingResult(text, text, Array.Empty<TypingEdit>());
        var protectedWords = PersonalWords.Clean(options.Dictionary).Concat(PersonalWords.Clean(ignored))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var edits = new List<TypingEdit>();
        var result = Tokens.Replace(text, match =>
        {
            var word = match.Value;
            if (protectedWords.Contains(word.Normalize(NormalizationForm.FormC)) || InAddress(text, match.Index, match.Length)) return word;
            string? replacement = null;
            if (options.AutoCorrect) Spelling.TryGetValue(word, out replacement);
            if (replacement == null && options.SimpleGrammar)
            {
                if (word == "i") replacement = "I";
                else Grammar.TryGetValue(word, out replacement);
            }
            if (replacement == null) return word;
            replacement = KeepCase(word, replacement);
            if (replacement == word) return word;
            edits.Add(new TypingEdit(match.Index, word, replacement));
            return replacement;
        });
        return new TypingResult(text, result, edits);
    }

    private static bool InAddress(string text, int start, int length)
    {
        int end = start + length;
        const string markers = "@/\\:_";
        if (start > 0 && markers.Contains(text[start - 1])) return true;
        if (end < text.Length && markers.Contains(text[end])) return true;
        // Do not alter domain names, file names or dotted identifiers, but do allow ordinary sentence punctuation.
        if (start > 1 && text[start - 1] == '.' && char.IsLetterOrDigit(text[start - 2])) return true;
        if (end + 1 < text.Length && text[end] == '.' && char.IsLetterOrDigit(text[end + 1])) return true;
        return false;
    }

    private static string KeepCase(string original, string replacement)
    {
        if (original.Length > 1 && original.All(c => !char.IsLetter(c) || char.IsUpper(c))) return replacement.ToUpperInvariant();
        return char.IsUpper(original[0]) ? char.ToUpperInvariant(replacement[0]) + replacement[1..] : replacement;
    }
}
