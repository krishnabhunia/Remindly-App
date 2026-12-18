using System.Text;

namespace Remindly.Core;

/// <summary>
/// One thing a Settings search can find. Related holds words a person may type without using its name.
/// </summary>
public sealed record SettingEntry(string Id, string Tab, string Section, string Name, string Description, string Related);

public sealed record SettingHit(SettingEntry Entry, string Why);

/// <summary>
/// Settings search finds names, descriptions, sections and related words. AND, OR, NOT and a leading minus
/// are supported; adjacent words mean AND. The Windows Settings page shows these pure-rule results.
/// </summary>
public static class SettingsSearch
{
    public const string Hint = "Search settings — try: font AND size";
    public const string Help = "Finds a setting by its name or a related word (“theme” finds Design, “trash” finds the Bin). " +
        "Join words with AND, OR, NOT — for example: ring OR snooze · popup NOT startup.";

    /// <summary>Settings in tab order, including Voice and Typing, then the two separate Fluent pages.</summary>
    public static readonly SettingEntry[] Catalogue =
    {
        new("tray", SettingsTabs.General, "General", "Keep running in the notification area when the window is closed",
            "Reminders keep working after you close the window", "tray minimize minimise background close exit quit hide"),
        new("phone", SettingsTabs.General, "Follows your phone", "Settings that follow your phone",
            "Time format, ring time, snooze length, sort and card details, read from the Android app",
            "clock 12-hour 24-hour am pm android snooze ring sound delay later badges mobile"),

        new("design", SettingsTabs.Appearance, "Look", "Design",
            "A · Fluent, B · Day Board, C · Command Dark, D · Today Hub",
            "theme layout look dark night black light board command hub style skin"),
        new("side", SettingsTabs.Appearance, "Look", "Buttons side",
            "Where buttons, Undo and row actions line up: left or right",
            "align alignment left right mouse position button undo travel"),
        new("icons", SettingsTabs.Appearance, "Look", "Action icons",
            "Always shown, or only when you point at a row", "hover icon icons row actions menu pointer"),
        new("colour", SettingsTabs.Appearance, "Look", "Coloured text",
            "List names, the day added and overdue dates in colour",
            "color colour colours colors multicolour multicolor highlight attractive plain"),
        new("scale", SettingsTabs.Appearance, "Text", "Text size for the whole app",
            "Makes every text bigger or smaller together", "font size zoom bigger larger smaller scale percent text"),
        new("textstyles", SettingsTabs.Appearance, "Text", "Text styles",
            "Font type, size, colour and bold for each part of the app",
            "font fonts size typeface type family bold colour color text heading title name"),

        new("pending", SettingsTabs.Tasks, "Task lists", "Task added without a list",
            "Always goes to Today's Pending", "pending inbox unsorted default no list today"),
        new("added", SettingsTabs.Tasks, "Task lists", "Show the day a task was added",
            "The added day never changes when you edit the task", "added created date timestamp card day"),
        new("sortlists", SettingsTabs.Tasks, "Sort and filter", "Default sort for lists",
            "Used until you pick another sort", "order arrange sort lists name progress newest recent"),
        new("sorttasks", SettingsTabs.Tasks, "Sort and filter", "Default sort for tasks",
            "Used until you pick another sort", "order arrange sort tasks due priority name added"),
        new("share", SettingsTabs.Tasks, "Sharing a list", "Shared text format",
            "What Copy and Share write: bought items, quantity, tags, status, numbers",
            "whatsapp copy share export text numbered status heading bought urgent"),

        new("popup", SettingsTabs.Alerts, "Reminder popups", "Popup layout",
            "How a reminder popup is laid out, with a sample", "popup window reminder dismiss close card notification alarm sample"),
        new("popstart", SettingsTabs.Alerts, "Reminder popups", "Show reminder popups when Windows starts",
            "Missed reminders at startup: each popup or one summary, the wait and the most at once",
            "startup boot login missed delay summary notification reminder"),

        new("voice-enabled", SettingsTabs.Voice, "Voice", "Enable voice commands",
            "One-shot offline English speech on this PC, English India preferred",
            "microphone mic listen speech recognition offline english india commands"),
        new("voice-seconds", SettingsTabs.Voice, "Voice", "Voice Undo time",
            "Independent 3, 5, 7, 10, 15, 30, 45 or 60 second command countdowns",
            "undo countdown timer seconds duration cancel held"),
        new("voice-corner", SettingsTabs.Voice, "Voice", "Voice popup corner",
            "Bottom left, bottom right, top left or top right inside the page",
            "corner popup position bottom top left right collapse expand"),
        new("typing-spelling", SettingsTabs.Typing, "Typing", "Auto-correct spelling",
            "Conservative offline corrections in task titles and notes with Undo correction",
            "spelling typo autocorrect correction mistake words"),
        new("typing-grammar", SettingsTabs.Typing, "Typing", "Simple grammar corrections",
            "Offline pronoun and contraction corrections; unknown names are not guessed",
            "grammar apostrophe contraction sentence correction typing"),
        new("typing-dictionary", SettingsTabs.Typing, "Personal dictionary", "Personal dictionary",
            "Add or remove protected words saved in this Windows profile",
            "dictionary names word saved protect add remove ignore"),

        new("google", SettingsTabs.Account, "Account & sync", "Google account",
            "Sign in, sign out, account setup and Sync now", "login sign in out email gmail account setup"),
        new("cloud", SettingsTabs.Account, "Account & sync", "Automatic two-way sync on this PC",
            "Keeps this PC and your phone the same", "phone android online firestore cloud live sync"),
        new("browser", SettingsTabs.Account, "Account & sync", "Sign-in browser",
            "The browser Google sign-in opens in", "chrome edge brave firefox default browser"),
        new("profiles", SettingsTabs.Account, "Profiles", "Profiles",
            "One window per Google ID: Start with Windows, rename, colour, desktop shortcut, remove",
            "startup boot autostart launch login user switch work personal shortcut rename"),
        new("backup", SettingsTabs.Account, "Backup and your phone", "Backup: import and export",
            "Save everything in one file, or bring in a backup from this PC or the phone",
            "export import restore load save file json data folder set-aside"),

        new("bin", SettingsTabs.Bin, "Own page in the menu", "Bin",
            "Deleted lists and tasks, kept 30 days", "trash delete deleted restore recycle recover remove"),
        new("about", SettingsTabs.About, "Own page in the menu", "About and updates",
            "Version, check for updates, update or downgrade, release notes",
            "version update upgrade downgrade release notes beta info github log"),
    };

    public static bool IsOwnPage(string? tab) => tab is SettingsTabs.Bin or SettingsTabs.About;
    public static SettingEntry? Entry(string id) => Catalogue.FirstOrDefault(e => e.Id == id);
    public static string Where(SettingEntry entry) => IsOwnPage(entry.Tab)
        ? (entry.Tab == SettingsTabs.Bin ? "Bin" : "About") + " — its own page in the menu"
        : $"Settings → {SettingsTabs.Label(entry.Tab)} → {entry.Section}";

    internal static string Words(string text)
    {
        var sb = new StringBuilder(" ");
        foreach (char c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb[^1] != ' ') sb.Append(' ');
        }
        if (sb[^1] != ' ') sb.Append(' ');
        return sb.ToString();
    }

    private sealed record Term(string Word, bool Not);
    private static List<List<Term>> Parse(string? query)
    {
        var alternatives = new List<List<Term>> { new() };
        bool not = false;
        foreach (var raw in (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string upper = raw.ToUpperInvariant();
            if (upper == "OR") { alternatives.Add(new()); not = false; continue; }
            if (upper == "AND") continue;
            if (upper == "NOT") { not = true; continue; }
            string token = raw;
            bool negative = not;
            not = false;
            if (token.Length > 1 && token[0] == '-') { negative = true; token = token[1..]; }
            string word = Words(token).Trim();
            if (word.Length == 0) continue;
            alternatives[^1].Add(new Term(word, negative));
        }
        return alternatives.Where(a => a.Any(t => !t.Not)).ToList();
    }

    public static bool HasWords(string? query) => Parse(query).Count > 0;
    private static bool Has(string hay, string word) => hay.Contains(" " + word, StringComparison.Ordinal);
    public static bool Matches(string? query, SettingEntry entry) => Explain(query, entry) != null;

    public static string? Explain(string? query, SettingEntry entry)
    {
        string own = Words(entry.Name + " " + entry.Description + " " + entry.Section + " " + SettingsTabs.Label(entry.Tab));
        string all = own + Words(entry.Related);
        foreach (var alternative in Parse(query))
        {
            if (alternative.Any(t => t.Not ? Has(all, t.Word) : !Has(all, t.Word))) continue;
            var related = alternative.FirstOrDefault(t => !t.Not && !Has(own, t.Word));
            return related == null ? "In its name" : $"Related word: {related.Word}";
        }
        return null;
    }

    public static List<SettingHit> Find(string? query, IEnumerable<SettingEntry>? entries = null)
    {
        var hits = new List<SettingHit>();
        foreach (var entry in entries ?? Catalogue)
            if (Explain(query, entry) is { } why) hits.Add(new SettingHit(entry, why));
        return hits.OrderBy(h => h.Why.StartsWith("Related", StringComparison.Ordinal)).ToList();
    }

    public static string CountLabel(int count, string query) => count switch
    {
        0 => $"No setting matches “{query.Trim()}”",
        1 => $"1 setting for “{query.Trim()}”",
        _ => $"{count} settings for “{query.Trim()}”",
    };
    public const string NoResultHelp = "Try one word, or join words with OR.";
}
