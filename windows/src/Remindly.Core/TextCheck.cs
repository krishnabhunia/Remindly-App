using System.IO.Compression;
using System.Text;

namespace Remindly.Core;

/// <summary>What happens to a task's words when it is added (Settings → Typing → When a task is added).</summary>
public static class CheckModes
{
    public const string Ask = "ASK";
    public const string Auto = "AUTO";
    public const string Off = "OFF";
    public const string Default = Ask;

    public static readonly (string Code, string Label, string Hint)[] Choices =
    {
        (Ask, "Ask before adding", "The check opens as a popup, every time. Nothing is added until you choose."),
        (Auto, "Correct and add at once", "No question. The message keeps Undo correction."),
        (Off, "Off", "Tasks are added exactly as typed."),
    };

    public static string Normalize(string? code) => (code ?? "").Trim().ToUpperInvariant() switch { Auto => Auto, Off => Off, _ => Ask };
}

/// <summary>What is shown while a task is typed (Settings → Typing → While typing).</summary>
public static class TypingMarkModes
{
    public const string Mark = "MARK";
    public const string Off = "OFF";
    public const string Default = Mark;

    public static readonly (string Code, string Label, string Hint)[] Choices =
    {
        (Mark, "Mark mistakes only", "Underlines while you type. Nothing changes until the task is added."),
        (Off, "Off", "No underlines while you type."),
    };

    public static string Normalize(string? code) => (code ?? "").Trim().ToUpperInvariant() == Off ? Off : Mark;
}

public enum IssueKind { Spelling, Grammar, Unknown }

/// <summary>
/// One finding of the check. <see cref="Start"/> and <see cref="Length"/> are the typed characters that
/// <see cref="Replacement"/> takes the place of; <see cref="From"/> and <see cref="To"/> are the words shown for it.
/// </summary>
public sealed record TextIssue(IssueKind Kind, int Start, int Length, string Replacement, string From, string To, string Why)
{
    /// <summary>False for a word that is only "not in the dictionary": nothing to change, it is added or ignored.</summary>
    public bool HasFix => Kind != IssueKind.Unknown;
    /// <summary>The word the personal dictionary would hold for this finding; empty for grammar.</summary>
    public string Word { get; init; } = "";
}

/// <summary>A run of the text for drawing: plain, marked as a finding, or changed by a correction.</summary>
public sealed record CheckedPart(string Text, IssueKind? Kind, bool Changed);

public sealed record CheckOptions(bool Spelling = true, bool Grammar = true, bool Unknown = true);

public sealed record TextCheckResult(string Text, IReadOnlyList<TextIssue> Issues)
{
    public bool Clean => Issues.Count == 0;
    public IEnumerable<TextIssue> Fixes => Issues.Where(i => i.HasFix);
    public IEnumerable<TextIssue> UnknownWords => Issues.Where(i => !i.HasFix);

    /// <summary>The text with the chosen corrections made (all of them when <paramref name="use"/> is null).</summary>
    public string Apply(Func<TextIssue, bool>? use = null)
    {
        var text = new StringBuilder(Text);
        foreach (var issue in Fixes.Where(i => use?.Invoke(i) ?? true).OrderByDescending(i => i.Start))
        {
            text.Remove(issue.Start, issue.Length);
            text.Insert(issue.Start, issue.Replacement);
        }
        return text.ToString();
    }

    /// <summary>Only the findings that lie in, or touch, the characters from <paramref name="start"/> to <paramref name="end"/>.</summary>
    public TextCheckResult Within(int start, int end) =>
        this with { Issues = Issues.Where(i => end > start ? i.Start < end && i.Start + i.Length > start : i.Start <= end && i.Start + i.Length >= start).ToList() };

    /// <summary>The typed text in runs, each finding marked with its kind.</summary>
    public IReadOnlyList<CheckedPart> TypedParts() => Parts(_ => false);

    /// <summary>The text as it will be added: chosen corrections in place and marked as changed.</summary>
    public IReadOnlyList<CheckedPart> ResultParts(Func<TextIssue, bool>? use = null) => Parts(i => i.HasFix && (use?.Invoke(i) ?? true));

    private List<CheckedPart> Parts(Func<TextIssue, bool> changed)
    {
        var parts = new List<CheckedPart>();
        int at = 0;
        foreach (var issue in Issues.OrderBy(i => i.Start))
        {
            if (issue.Start > at) parts.Add(new CheckedPart(Text[at..issue.Start], null, false));
            if (changed(issue)) { if (issue.Replacement.Length > 0) parts.Add(new CheckedPart(issue.Replacement, issue.Kind, true)); }
            else parts.Add(new CheckedPart(Text.Substring(issue.Start, issue.Length), issue.Kind, false));
            at = issue.Start + issue.Length;
        }
        if (at < Text.Length) parts.Add(new CheckedPart(Text[at..], null, false));
        return parts;
    }
}

/// <summary>
/// The spelling and grammar check that runs before a task is added (approved 19 Dec 2026). It works on this PC with
/// no internet: an English word list (SCOWL, American and British spellings), the person's own dictionary, a short
/// list of common slips, and a few grammar rules — a capital letter at the start, "a" or "an", the same word twice,
/// "I", and "by" typed for "buy" at the start of a task. A spelling correction is offered only when it is a safe
/// one (a known slip, two letters swapped, a doubled letter, or the only close word of a long word); every other
/// word that is not in the dictionary is reported as such, to be added to the personal dictionary or ignored.
/// Words in capitals, words with a capital inside, and anything with a digit, @, / or a dot inside are left alone.
/// </summary>
public static class TextCheck
{
    public const string WhySpelling = "spelling";
    public const string WhyApostrophe = "missing apostrophe";
    public const string WhyUnknown = "not in the dictionary";
    public const string WhyCapital = "capital letter at the start";
    public const string WhyTwice = "the same word twice";
    public const string WhyVowel = "before a vowel sound";
    public const string WhyConsonant = "before a consonant sound";
    public const string WhyI = "“I” is a capital letter";
    public const string WhyBuy = "“buy” fits this sentence";

    /// <param name="Whole">The hyphenated word this word is a part of ("follow-up" for "follow"), else the word itself.</param>
    private readonly record struct Token(int Start, string Text, bool SentenceStart, bool AfterWord, string Whole)
    {
        public int End => Start + Text.Length;
    }

    public static TextCheckResult Check(string? text, IEnumerable<string>? personal = null, CheckOptions? options = null)
    {
        text ??= "";
        options ??= new CheckOptions();
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in personal ?? Array.Empty<string>())
            if (!string.IsNullOrWhiteSpace(word)) own.Add(Plain(word.Trim()));
        var issues = new List<TextIssue>();
        var tokens = Tokens(text);

        // The spelling a word gets from its own correction ("unifrom" → "uniform"); null when it has none.
        string? SpellingFix(Token t)
        {
            string typed = t.Text, low = Plain(typed).ToLowerInvariant();
            if (!options.Spelling || typed.Length < 2 || !typed.Any(char.IsLower)) return null;
            if (t.Whole.Length != typed.Length && own.Contains(Plain(t.Whole))) return null;
            string root = low.Length > 2 && low.EndsWith("'s", StringComparison.Ordinal) ? low[..^2] : low;
            bool known = own.Contains(low) || own.Contains(root) || Words.Contains(low) || Words.Contains(root);
            if (!own.Contains(low) && Slips.TryGetValue(low, out var slip)) return slip;
            bool upperFirst = char.IsUpper(typed[0]), upperInside = typed.Skip(1).Any(char.IsUpper);
            return !known && !upperInside && (!upperFirst || t.SentenceStart) && Suggest(root) is { } close ? close + typed[root.Length..] : null;
        }

        for (int n = 0; n < tokens.Count; n++)
        {
            var w = tokens[n];
            string raw = w.Text, lower = Plain(raw).ToLowerInvariant();
            if (raw.Length >= 2 && !raw.Any(char.IsLower)) continue;   // EMI, KYC, UPI: left alone
            bool capital = char.IsUpper(raw[0]), innerUpper = raw.Skip(1).Any(char.IsUpper);
            string stem = lower.Length > 2 && lower.EndsWith("'s", StringComparison.Ordinal) ? lower[..^2] : lower;
            string stemTyped = raw[..stem.Length], tail = raw[stem.Length..];
            Token? next = n + 1 < tokens.Count && tokens[n + 1].AfterWord ? tokens[n + 1] : null;

            if (options.Grammar && w.AfterWord && n > 0 && lower.Length > 1 && lower is not ("had" or "that")
                && Plain(tokens[n - 1].Text).ToLowerInvariant() == lower)
            {
                var first = tokens[n - 1];
                issues.Add(new TextIssue(IssueKind.Grammar, first.End, w.End - first.End, "", first.Text + " " + raw, first.Text, WhyTwice));
                continue;
            }

            // A hyphenated word saved in the personal dictionary ("dmart-style") covers each of its parts.
            if (w.Whole.Length != raw.Length && own.Contains(Plain(w.Whole))) continue;
            bool inList = own.Contains(lower) || own.Contains(stem) || Words.Contains(lower) || Words.Contains(stem);
            // A word known only from the personal dictionary keeps the spelling it was typed with, capital included:
            // saving "dmart" must not start a correction to "Dmart".
            bool taught = inList && !Words.Contains(lower) && !Words.Contains(stem);
            if (options.Spelling && raw.Length >= 2)
            {
                string? fix = SpellingFix(w);
                if (fix != null)
                {
                    bool upper = capital || (w.SentenceStart && options.Grammar);
                    string to = upper ? Cap(fix) : fix;
                    string why = fix.Contains('\'') && !lower.Contains('\'') ? WhyApostrophe : WhySpelling;
                    issues.Add(new TextIssue(IssueKind.Spelling, w.Start, raw.Length, to, raw, to, why) { Word = stemTyped });
                    continue;
                }
                if (!inList)
                {
                    if (options.Unknown) issues.Add(new TextIssue(IssueKind.Unknown, w.Start, raw.Length, raw, raw, raw, WhyUnknown) { Word = stemTyped });
                    continue;
                }
            }

            if (!options.Grammar) continue;
            string? better = null, reason = null;
            if (lower == "i") { if (raw != "I") { better = "I"; reason = WhyI; } }
            else if (raw[0] == 'i' && lower.StartsWith("i'", StringComparison.Ordinal)) { better = "I" + raw[1..]; reason = WhyI; }
            else if (lower is "a" or "an" && next is { } after && after.Text.Length > 1 && after.Text.Any(char.IsLower))
            {
                // The article goes with the word as it will be spelled: "a unifrom" stays "a" beside "uniform".
                string want = VowelSound(Plain(SpellingFix(after) ?? after.Text).ToLowerInvariant()) ? "an" : "a";
                if (want != lower) { better = capital ? Cap(want) : want; reason = want == "an" ? WhyVowel : WhyConsonant; }
            }
            else if (n == 0 && lower == "by" && next is { } bought && MeansBuy(bought.Text)) { better = "Buy"; reason = WhyBuy; }
            if (w.SentenceStart && char.IsLower(raw[0]) && !innerUpper && ((inList && !taught) || raw.Length == 1))
            {
                better = Cap(better ?? raw);
                reason ??= WhyCapital;
            }
            if (better != null && better != raw) issues.Add(new TextIssue(IssueKind.Grammar, w.Start, raw.Length, better, raw, better, reason!));
        }
        return new TextCheckResult(text, issues);
    }

    /// <summary>"2 spelling · 1 grammar · 1 not in dictionary" — the line beside the popup's title.</summary>
    public static string Summary(TextCheckResult result)
    {
        var parts = new List<string>();
        int spelling = result.Issues.Count(i => i.Kind == IssueKind.Spelling), grammar = result.Issues.Count(i => i.Kind == IssueKind.Grammar),
            unknown = result.Issues.Count(i => i.Kind == IssueKind.Unknown);
        if (spelling > 0) parts.Add(spelling + " spelling");
        if (grammar > 0) parts.Add(grammar + " grammar");
        if (unknown > 0) parts.Add(unknown + " not in dictionary");
        return string.Join(" · ", parts);
    }

    /// <summary>"2 words corrected." for the message after a task is added.</summary>
    public static string CorrectedNote(int count) => count == 1 ? "1 word corrected." : count + " words corrected.";

    public static string KindLabel(IssueKind kind) => kind switch
    {
        IssueKind.Spelling => "Spelling",
        IssueKind.Grammar => "Grammar",
        _ => "Not in dictionary",
    };

    // ───────────────────────── words ─────────────────────────

    private static List<Token> Tokens(string text)
    {
        var tokens = new List<Token>();
        bool sentence = true;
        int previousEnd = -1, i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                if (c is '\n' or '\r') { sentence = true; previousEnd = -1; }
                i++;
                continue;
            }
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            int end = i;
            if (LeftAlone(text, start, end)) { previousEnd = -1; sentence = EndsSentence(text, start, end); continue; }
            int at = start;
            while (at < end)
            {
                if (!char.IsLetter(text[at])) { at++; continue; }
                int from = at;
                while (at < end && (char.IsLetter(text[at]) || (IsApostrophe(text[at]) && at + 1 < end && char.IsLetter(text[at + 1])))) at++;
                bool afterWord = previousEnd >= 0 && previousEnd < from && OnlySpaces(text, previousEnd, from);
                tokens.Add(new Token(from, text[from..at], sentence, afterWord, Whole(text, from, at, start, end)));
                sentence = false;
                previousEnd = at;
            }
            // "milk, eggs" and "(milk) eggs": the next word does not directly follow this one.
            if (previousEnd != end) previousEnd = -1;
            if (EndsSentence(text, start, end)) sentence = true;
        }
        return tokens;
    }

    /// <summary>The run of letters, apostrophes and hyphens around a word, without hyphens at its ends.</summary>
    private static string Whole(string text, int from, int to, int start, int end)
    {
        static bool Part(char c) => char.IsLetter(c) || IsApostrophe(c) || c == '-';
        int left = from, right = to;
        while (left > start && Part(text[left - 1])) left--;
        while (right < end && Part(text[right])) right++;
        while (left < from && !char.IsLetter(text[left])) left++;
        while (right > to && !char.IsLetter(text[right - 1])) right--;
        return text[left..right];
    }

    private static bool LeftAlone(string text, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            char c = text[i];
            if (char.IsDigit(c) || c is '@' or '/' or '\\' or '_' or '#') return true;
            if (c == '.' && i > start && i + 1 < end && char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i + 1])) return true;
        }
        return false;
    }

    private static bool EndsSentence(string text, int start, int end)
    {
        int i = end - 1;
        while (i >= start && text[i] is '"' or '\'' or '’' or '”' or ')' or ']') i--;
        return i >= start && text[i] is '.' or '!' or '?';
    }

    private static bool OnlySpaces(string text, int from, int to)
    {
        for (int i = from; i < to; i++) if (text[i] is not (' ' or '\t')) return false;
        return true;
    }

    private static bool IsApostrophe(char c) => c is '\'' or '’';
    private static string Plain(string word) => word.Replace('’', '\'');
    private static string Cap(string word) => word.Length == 0 || char.IsUpper(word[0]) ? word : char.ToUpperInvariant(word[0]) + word[1..];

    // ───────────────────────── spelling ─────────────────────────

    /// <summary>Slips that are corrected whatever the word list says: letters swapped, a doubled letter, no apostrophe.</summary>
    private static readonly Dictionary<string, string> Slips = new(StringComparer.Ordinal)
    {
        ["teh"] = "the", ["adn"] = "and", ["taht"] = "that", ["thier"] = "their", ["wich"] = "which",
        ["recieve"] = "receive", ["recieved"] = "received", ["reciept"] = "receipt", ["recipt"] = "receipt",
        ["tomorow"] = "tomorrow", ["tommorow"] = "tomorrow", ["tommorrow"] = "tomorrow",
        ["becuase"] = "because", ["beacuse"] = "because", ["freind"] = "friend", ["seperate"] = "separate",
        ["definately"] = "definitely", ["occured"] = "occurred", ["calender"] = "calendar",
        ["appoinment"] = "appointment", ["appointmnet"] = "appointment", ["vegtables"] = "vegetables", ["vegatables"] = "vegetables",
        ["medecine"] = "medicine", ["docter"] = "doctor", ["electricty"] = "electricity", ["shedule"] = "schedule",
        ["mesage"] = "message", ["messge"] = "message", ["pasword"] = "password", ["acount"] = "account",
        ["adress"] = "address", ["buisness"] = "business", ["wensday"] = "Wednesday", ["wednsday"] = "Wednesday",
        ["febuary"] = "February", ["saterday"] = "Saturday", ["thrusday"] = "Thursday", ["tuseday"] = "Tuesday",
        ["alot"] = "a lot", ["cant"] = "can't", ["wont"] = "won't", ["dont"] = "don't", ["doesnt"] = "doesn't",
        ["didnt"] = "didn't", ["isnt"] = "isn't", ["wasnt"] = "wasn't", ["arent"] = "aren't", ["werent"] = "weren't",
        ["havent"] = "haven't", ["hasnt"] = "hasn't", ["hadnt"] = "hadn't", ["couldnt"] = "couldn't",
        ["wouldnt"] = "wouldn't", ["shouldnt"] = "shouldn't", ["im"] = "I'm", ["ive"] = "I've", ["youre"] = "you're",
        ["theyre"] = "they're", ["thats"] = "that's", ["whats"] = "what's",
    };

    /// <summary>
    /// A safe correction for a word that is not in the word list, or null. Safe means: two neighbouring letters
    /// swapped, one letter of a doubled pair missing or extra — or, for a word of seven letters or more, the only
    /// word one letter away. The first letter is never changed. Short words with several close words ("dmart":
    /// dart, mart, smart) get no correction: they are asked about as "not in the dictionary".
    /// </summary>
    internal static string? Suggest(string word)
    {
        if (word.Length < 3 || word.Length > 24 || word.Contains('\'')) return null;
        string? best = null;
        int bestTier = int.MaxValue;
        void Try(string candidate)
        {
            if (Words.Tier(candidate) is int tier && tier < bestTier) { best = candidate; bestTier = tier; }
        }
        for (int i = 1; i + 1 < word.Length; i++)
            if (word[i] != word[i + 1]) Try(word[..i] + word[i + 1] + word[i] + word[(i + 2)..]);       // letters swapped
        for (int i = 1; i < word.Length; i++)
        {
            if (word[i] == word[i - 1]) Try(word[..i] + word[(i + 1)..]);                               // doubled by mistake
            Try(word[..i] + word[i - 1] + word[i..]);                                                   // should be doubled
        }
        Try(word + word[^1]);
        if (best != null) return best;
        if (word.Length < 7) return null;

        var close = new HashSet<string>(StringComparer.Ordinal);
        void Near(string candidate) { if (Words.Tier(candidate) is int tier && tier <= 55) close.Add(candidate); }
        for (int i = 1; i < word.Length; i++) Near(word[..i] + word[(i + 1)..]);                        // a letter too many
        for (int i = 1; i <= word.Length; i++)
            for (char c = 'a'; c <= 'z'; c++) Near(word[..i] + c + word[i..]);                          // a letter missing
        for (int i = 1; i < word.Length; i++)
            for (char c = 'a'; c <= 'z'; c++) if (c != word[i]) Near(word[..i] + c + word[(i + 1)..]);  // a wrong letter
        return close.Count == 1 ? close.First() : null;
    }

    // ───────────────────────── grammar ─────────────────────────

    private static readonly string[] ConsonantSoundStarts =
    {
        "univers", "uniform", "union", "unit", "uniq", "unic", "unil", "unis", "use", "usu", "usag", "util", "uten",
        "uter", "utop", "euro", "eul", "euph", "ubiq", "urin", "ukul",
    };
    private static readonly string[] VowelSoundStarts = { "hour", "honest", "honor", "honour", "heir" };

    internal static bool VowelSound(string word)
    {
        if (word is "one" or "ones" or "once" or "oneself" or "one's") return false;
        if (ConsonantSoundStarts.Any(s => word.StartsWith(s, StringComparison.Ordinal))) return false;
        if (VowelSoundStarts.Any(s => word.StartsWith(s, StringComparison.Ordinal))) return true;
        return word.Length > 0 && "aeiou".Contains(word[0]);
    }

    /// <summary>Words after a leading "by" that keep it as "by": a day, a time, a person, a way of sending or paying.</summary>
    private static readonly HashSet<string> AfterBy = new(StringComparer.Ordinal)
    {
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "mon", "tue", "tues", "wed", "thu", "thur",
        "thurs", "fri", "sat", "sun", "today", "tomorrow", "tonight", "noon", "midnight", "eod", "next", "this", "that", "the",
        "end", "morning", "evening", "afternoon", "night", "january", "february", "march", "april", "may", "june", "july",
        "august", "september", "october", "november", "december", "month", "week", "weekend", "year", "then", "now", "when",
        "default", "hand", "phone", "email", "post", "courier", "cash", "card", "cheque", "check", "mistake", "myself", "me",
        "him", "her", "them", "us", "a", "an", "my", "his", "their", "our", "all", "any", "each", "every", "some", "car", "bus",
        "train", "taxi", "cab", "bike", "road", "air", "sea", "flight", "metro", "auto", "mail", "text", "call", "name", "date",
        "time", "lunch", "dinner", "and", "or", "far", "law", "chance", "choice", "design", "accident", "itself", "yourself",
    };

    private static bool MeansBuy(string nextTyped)
    {
        if (!char.IsLower(nextTyped[0]) || nextTyped.Length < 3) return false;   // "by Rahul", "by HR"
        string next = Plain(nextTyped).ToLowerInvariant();
        return Words.Contains(next) && !AfterBy.Contains(next);
    }
}

/// <summary>The English word list of the check, read once from the list built into the app (SCOWL, sizes 10 to 60).</summary>
public static class Words
{
    private static readonly Lazy<Dictionary<string, byte>> All = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    public static int Count => All.Value.Count;
    public static bool Contains(string lower) => All.Value.ContainsKey(lower);
    /// <summary>How common a word is: 10 (most common) to 60, or null when it is not in the list.</summary>
    public static int? Tier(string lower) => All.Value.TryGetValue(lower, out var tier) ? tier : null;

    private static Dictionary<string, byte> Load()
    {
        var words = new Dictionary<string, byte>(100_000, StringComparer.Ordinal);
        using var raw = typeof(Words).Assembly.GetManifestResourceStream("words-en.txt.gz");
        if (raw == null) return words;
        using var unzipped = new GZipStream(raw, CompressionMode.Decompress);
        using var reader = new StreamReader(unzipped, Encoding.UTF8);
        byte tier = 60;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            if (line[0] == '=') { tier = byte.TryParse(line.AsSpan(1), out var t) ? t : (byte)60; continue; }
            words.TryAdd(line, tier);
        }
        return words;
    }
}

/// <summary>The personal dictionary: the person's own words, which the check never marks. Kept on this PC.</summary>
public static class PersonalWords
{
    public const int MaxLength = 40;

    /// <summary>Letters, with an apostrophe or a hyphen inside: one word, up to 40 characters.</summary>
    public static bool IsValid(string? word)
    {
        string w = (word ?? "").Trim();
        return w.Length is >= 2 and <= MaxLength && char.IsLetter(w[0]) && char.IsLetter(w[^1])
            && w.All(c => char.IsLetter(c) || c is '\'' or '’' or '-');
    }

    public static bool Has(IEnumerable<string>? words, string word) =>
        (words ?? Array.Empty<string>()).Any(w => string.Equals(w, word.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Trimmed, valid, no word twice (capitals aside), in A to Z order.</summary>
    public static List<string> Normalize(IEnumerable<string>? words) =>
        (words ?? Array.Empty<string>()).Where(IsValid).Select(w => w.Trim().Replace('’', '\''))
            .GroupBy(w => w, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(w => w, StringComparer.OrdinalIgnoreCase).ToList();

    public static List<string> Add(IEnumerable<string>? words, string word) =>
        IsValid(word) ? Normalize((words ?? Array.Empty<string>()).Append(word)) : Normalize(words);

    public static List<string> Remove(IEnumerable<string>? words, string word) =>
        Normalize((words ?? Array.Empty<string>()).Where(w => !string.Equals(w, word.Trim(), StringComparison.OrdinalIgnoreCase)));
}

/// <summary>Where the check before adding is offered, and this PC's choices for it as the check needs them.</summary>
public static class TextCheckRules
{
    /// <summary>Design A first (approved 19 Dec 2026); designs B, C and D and the Android app follow later.</summary>
    public static bool Offered(string? design) => Designs.OwnPages(design);

    public static CheckOptions Options(AppSettings s) => new(s.CheckSpelling, s.CheckGrammar, s.AskUnknownWords);

    /// <summary>
    /// The check of text about to be added, or null when it is not to be checked here: off, another design, or
    /// nothing found. With "Correct and add at once" a result with only unknown words is null too: nothing to change.
    /// </summary>
    public static TextCheckResult? ForAdd(string? text, AppSettings s, string? design, bool placeOn)
    {
        string mode = CheckModes.Normalize(s.AddCheck);
        if (!placeOn || mode == CheckModes.Off || !Offered(design) || (!s.CheckSpelling && !s.CheckGrammar)) return null;
        var options = Options(s);
        if (mode == CheckModes.Auto) options = options with { Unknown = false };
        var result = TextCheck.Check(text, s.PersonalDictionary, options);
        return result.Clean ? null : result;
    }

    /// <summary>
    /// The part of <paramref name="now"/> that differs from <paramref name="before"/>: what lies between the
    /// beginning and the end the two texts share. Empty (start = end) when words were only removed.
    /// </summary>
    public static (int Start, int End) ChangedSpan(string before, string now)
    {
        int head = 0, most = Math.Min(before.Length, now.Length);
        while (head < most && before[head] == now[head]) head++;
        int tail = 0;
        while (tail < most - head && before[before.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;
        return (head, now.Length - tail);
    }

    /// <summary>
    /// The check of a text that is being edited: only the words the edit changed are asked about, so a word that
    /// was kept as typed before is not asked about, or corrected at once, again. A new text is checked whole.
    /// Null when the text did not change or nothing is found in the changed part.
    /// </summary>
    public static TextCheckResult? ForEdit(string? before, string? now, AppSettings s, string? design, bool placeOn)
    {
        string was = before ?? "", text = now ?? "";
        if (was.Length == 0) return ForAdd(text, s, design, placeOn);
        if (was == text || ForAdd(text, s, design, placeOn) is not { } found) return null;
        var (start, end) = ChangedSpan(was, text);
        var changed = found.Within(start, end);
        return changed.Clean ? null : changed;
    }

    /// <summary>
    /// A spoken task is corrected at once, with no question: only what can be corrected counts, and null means
    /// the words are used as heard (nothing to correct, the check is off, or voice is not ticked under Check in).
    /// </summary>
    public static TextCheckResult? ForVoice(string? text, AppSettings s, string? design)
    {
        if (!s.CheckVoice || CheckModes.Normalize(s.AddCheck) == CheckModes.Off || !Offered(design) || (!s.CheckSpelling && !s.CheckGrammar)) return null;
        var result = TextCheck.Check(text, s.PersonalDictionary, Options(s) with { Unknown = false });
        return result.Clean ? null : result;
    }

    /// <summary>The findings to underline while typing, or none when marks are off or the design has no check.</summary>
    public static IReadOnlyList<TextIssue> Marks(string? text, AppSettings s, string? design)
    {
        if (TypingMarkModes.Normalize(s.TypingMarks) == TypingMarkModes.Off || !Offered(design) || (!s.CheckSpelling && !s.CheckGrammar))
            return Array.Empty<TextIssue>();
        return TextCheck.Check(text, s.PersonalDictionary, Options(s)).Issues;
    }
}
