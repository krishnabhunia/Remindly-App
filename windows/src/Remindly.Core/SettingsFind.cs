using System.Text;

namespace Remindly.Core;

/// <summary>
/// One thing a Settings search can find. <paramref name="Related"/> holds the related words: what a person may
/// type for it without using its name ("dark" for Design, "trash" for Bin).
/// </summary>
public sealed record SettingEntry(string Id, string Tab, string Section, string Name, string Description, string Related);

/// <summary>A found setting, with why it was found: its own words, or a related word.</summary>
public sealed record SettingHit(SettingEntry Entry, string Why);

/// <summary>
/// Round 3, step 6 (approved 12 Dec 2026): search in Settings (design A). The tabs are <see cref="SettingsTabs"/> of 2.39. A word finds a setting by its name, its
/// description, its section or a related word. Words can be joined with AND, OR and NOT; a "-" before a word
/// means NOT; words side by side mean AND. Pure rules; the Windows Settings page (design A) shows the results.
/// </summary>
public static class SettingsSearch
{
    public const string Hint = "Search settings — try: font AND size";
    public const string Help = "Finds a setting by its name or a related word (“theme” finds Design, “trash” finds the Bin). " +
        "Join words with AND, OR, NOT — for example: ring OR snooze · popup NOT startup.";

    /// <summary>Every setting of the Windows app in design A, in the order of the tabs (2.39), then the two own pages.</summary>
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
            "Show actions on hover or always. Choose a popup style, animation and timing.",
            "menu pointer point keyboard focus floating bar above below task text expanding row opens " +
            "icons in place of the labels fade in fade out time delay wait before showing hiding reduced motion always shown"),
        new("cards", SettingsTabs.Appearance, "Look", "List and task cards",
            "A · Compact rows, B · Tiles, C · Two panes, D · Board, or Classic",
            "card cards deck layout view tile tiles grid gallery board column columns kanban pane panes split rows row compact classic list lists task tasks"),
        new("colour", SettingsTabs.Appearance, "Look", "Coloured text",
            "List names, the day added and overdue dates in colour",
            "color colour colours colors multicolour multicolor highlight attractive plain"),
        new("scale", SettingsTabs.Appearance, "Text", "Text size for the whole app",
            "Makes every text bigger or smaller together", "font size zoom bigger larger smaller scale percent text"),
        new("textstyles", SettingsTabs.Appearance, "Text", "Text styles",
            "Font type, size, colour and bold for each part of the app",
            "font fonts size typeface type family bold colour color text heading title name"),

        new("pending", SettingsTabs.Tasks, "Task lists", "Task added without a list",
            "Always goes to Un-grouped", "pending inbox unsorted ungrouped un-grouped default no list today"),
        new("addpending", SettingsTabs.Tasks, "Task lists", "Start with “Also add to Today's Pending” ticked",
            "The checkbox on a new task and beside quick add", "pending today checkbox tick reference copy default also add"),
        new("pendingdone", SettingsTabs.Tasks, "Task lists", "A task marked Done in Today's Pending",
            "Leaves the next morning, or at once", "pending today done completed leave remove next day morning"),
        new("listlevels", SettingsTabs.Tasks, "Task lists", "Lists inside lists",
            "Any number of levels, or at most 3", "nested nest sub sublist sub-list inside parent child tree levels folder move"),
        new("added", SettingsTabs.Tasks, "Task lists", "Show the day a task was added",
            "The added day never changes when you edit the task", "added created date timestamp card day"),
        new("sortlists", SettingsTabs.Tasks, "Sort and filter", "Default sort for lists",
            "Used until you pick another sort", "order arrange sort lists name progress newest recent"),
        new("sorttasks", SettingsTabs.Tasks, "Sort and filter", "Default sort for tasks",
            "Used until you pick another sort", "order arrange sort tasks due priority name added"),
        new("share", SettingsTabs.Tasks, "Sharing a list", "Shared text format",
            "What Copy and Share write: bought items, quantity, tags, status, numbers",
            "whatsapp copy share export text numbered status heading bought urgent"),

        new("pendingalarm", SettingsTabs.Alerts, "Today's Pending alarm", "Ring while Today's Pending has pending tasks",
            "The gap between rings, the ring hours and the next-day rule", "alarm ring pending today interval gap every minutes hours repeat remind nag stop pause sound popup"),
        new("popup", SettingsTabs.Alerts, "Reminder popups", "Popup layout",
            "How a reminder popup is laid out, with a sample", "popup window reminder dismiss close card notification alarm sample"),
        new("popstart", SettingsTabs.Alerts, "Reminder popups", "Show reminder popups when Windows starts",
            "Missed reminders at startup: each popup or one summary, the wait and the most at once",
            "startup boot login missed delay summary notification reminder"),

        new("addcheck", SettingsTabs.Typing, "When a task is added", "Check before adding",
            "Spelling and grammar are checked in a popup before a task is added, or corrected at once",
            "spell spelling grammar check correct autocorrect auto-correct typo mistake popup add proof"),
        new("checkfor", SettingsTabs.Typing, "When a task is added", "What the check looks at",
            "Spelling, grammar; quick add, the New task and edit popup, tasks added by voice",
            "spell spelling grammar capital article quick add editor voice speech where"),
        new("unknownword", SettingsTabs.Typing, "When a task is added", "Words missing from the dictionary",
            "Ask to add the word to my dictionary, or leave it without asking", "unknown word name brand ask ignore dictionary"),
        new("typingmarks", SettingsTabs.Typing, "While typing", "Mark mistakes while typing",
            "Underlines under the words the check would ask about", "underline squiggle red mark typing type spell spelling live"),
        new("dictionary", SettingsTabs.Typing, "Personal dictionary", "Personal dictionary",
            "Your own words, which the check never marks: add or remove a word",
            "dictionary word words custom own name brand add remove learn spell spelling"),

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

    /// <summary>The Bin and About: pages of their own in design A's menu, not tabs of Settings.</summary>
    public static bool IsOwnPage(string? tab) => tab is SettingsTabs.Bin or SettingsTabs.About;

    public static SettingEntry? Entry(string id) => Catalogue.FirstOrDefault(e => e.Id == id);

    /// <summary>"Settings → Appearance → Look", or "Bin — its own page in the menu".</summary>
    public static string Where(SettingEntry entry) => IsOwnPage(entry.Tab)
        ? (entry.Tab == SettingsTabs.Bin ? "Bin" : "About") + " — its own page in the menu"
        : $"Settings → {SettingsTabs.Label(entry.Tab)} → {entry.Section}";

    /// <summary>Lower-case words separated by single spaces, with a space at both ends, so " word" finds a word's start.</summary>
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

    /// <summary>The query as alternatives (OR); every alternative is a list of words that must (or must not) be there.</summary>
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

    /// <summary>True when the query has at least one word to look for.</summary>
    public static bool HasWords(string? query) => Parse(query).Count > 0;

    private static bool Has(string hay, string word) => hay.Contains(" " + word, StringComparison.Ordinal);

    public static bool Matches(string? query, SettingEntry entry) => Explain(query, entry) != null;

    /// <summary>Null when the setting does not match; otherwise why it was found.</summary>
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

    /// <summary>The settings a query finds, in the order of the tabs. Those found by their own words come first.</summary>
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
