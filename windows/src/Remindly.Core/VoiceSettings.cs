using System.Text.RegularExpressions;
using Remindly.Core.Updates;

namespace Remindly.Core;

/// <summary>Reversible changes to one preference, independent of unrelated edits and sync updates.</summary>
public sealed record VoicePreference(string Summary, Func<AppSettings, AppSettings?> Apply,
    Func<AppSettings, AppSettings?> Undo, string? Problem = null, bool Restyle = false)
{
    public static VoicePreference Error(string reason) => new("", _ => null, _ => null, reason);

    // The closures deliberately retain the edited value only, never a profile or a full settings snapshot.
    internal static VoicePreference Change<T>(string summary, T before, T after,
        Func<AppSettings, T> read, Func<AppSettings, T, AppSettings> write, bool restyle = false,
        Func<AppSettings, bool>? enabled = null)
    {
        bool Same(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);
        if (Same(before, after)) return Error("Already set. " + summary);
        return new(summary,
            s => Same(read(s), before) && (enabled?.Invoke(s) ?? true) ? write(s, after) : null,
            s => Same(read(s), after) ? write(s, before) : null, Restyle: restyle);
    }
}

/// <summary>One spoken Settings change. Only registered labels and actual selectable values are accepted.</summary>
public static class VoicePreferences
{
    public static readonly int[] UndoTimes = [3, 5, 7, 10, 15, 30, 45, 60];
    public static readonly (string Code, string Label)[] Corners =
        [("bl", "Bottom left"), ("br", "Bottom right"), ("tl", "Top left"), ("tr", "Top right")];

    public static string Words(string spoken)
    {
        var words = Regex.Replace(spoken.Trim().TrimEnd('.', ',', '!', '?').ToLowerInvariant()
            .Replace("color", "colour").Replace("’", "'").Replace("'", "").Replace("‑", "-")
            .Replace("&", " and ").Replace("%", " percent "), @"\s+", " ").Trim();
        words = Regex.Replace(words, @"(?<=\p{L})-(?=\p{L})", " ").Replace("start up ", "startup ");
        return words.StartsWith("please ", StringComparison.Ordinal) ? words[7..] : words;
    }

    // Convert the common spoken forms into one setting and one choice. No fuzzy matches.
    public static (string Key, string Value) Split(string words)
    {
        foreach (var prefix in new[] { "turn on ", "switch on ", "enable ", "turn off ", "switch off ", "disable " })
            if (words.StartsWith(prefix, StringComparison.Ordinal))
                return (words[prefix.Length..], prefix is "disable " || prefix.EndsWith("off ", StringComparison.Ordinal) ? "off" : "on");
        var w = words;
        foreach (var verb in new[] { "set ", "change ", "switch ", "put ", "turn " })
            if (w.StartsWith(verb, StringComparison.Ordinal)) { w = w[verb.Length..]; break; }
        if (w.StartsWith("the ", StringComparison.Ordinal)) w = w[4..];
        // Preserve prepositions in labels such as “List name on top” and “Close to tray”.
        foreach (var suffix in new[] { " on", " off" })
            if (w.EndsWith(suffix, StringComparison.Ordinal) && !w.EndsWith(" to" + suffix, StringComparison.Ordinal))
                return (w[..^suffix.Length], suffix.Trim());
        int index = w.LastIndexOf(" to ", StringComparison.Ordinal);
        if (index > 0) return (w[..index], w[(index + 4)..]);
        foreach (var separator in new[] { " on the ", " on " })
        {
            index = w.LastIndexOf(separator, StringComparison.Ordinal);
            if (index > 0) return (w[..index], w[(index + separator.Length)..]);
        }
        foreach (var suffix in new[] { " left", " right" })
            if (w.EndsWith(suffix, StringComparison.Ordinal)) return (w[..^suffix.Length], suffix.Trim());
        return ("", "");
    }

    // Bare values use the setting's unit. Leave mismatched suffixes intact so Number rejects them.
    private static int InUnit(string value, string unit) =>
        Number(Regex.Replace(value, $@"(?: |(?<=\d))(?:{unit})$", ""));

    internal static int Number(string number)
    {
        return number switch
        {
            "zero" => 0, "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
            "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9,
            "ten" => 10, "eleven" => 11, "twelve" => 12, "thirteen" => 13, "fourteen" => 14, "fifteen" => 15,
            "sixteen" => 16, "seventeen" => 17, "eighteen" => 18, "nineteen" => 19, "twenty" => 20,
            "thirty" => 30, "forty" => 40, "fifty" => 50, "sixty" => 60, "seventy" => 70, "eighty" => 80, "ninety" => 90,
            "one hundred" => 100, "one hundred fifteen" or "one hundred and fifteen" => 115,
            "one hundred thirty" or "one hundred and thirty" => 130, "one hundred fifty" or "one hundred and fifty" => 150,
            _ => ParseCompound(number)
        };

        static int ParseCompound(string text)
        {
            if (int.TryParse(text, out var n)) return n;
            var pair = text.Split(' ');
            if (pair.Length != 2) return -1;
            int tens = Number(pair[0]), units = Number(pair[1]);
            return tens is >= 20 and <= 90 && tens % 10 == 0 && units is >= 1 and <= 9 ? tens + units : -1;
        }
    }

    public static VoicePreference? Parse(string spoken, AppSettings settings, Func<IEnumerable<string>>? fonts = null)
    {
        var words = Words(spoken);
        var (key, value) = Split(words);
        if (words.StartsWith("use design ", StringComparison.Ordinal)) (key, value) = ("design", words[11..]);
        if (words is "reset all text to default" or "reset text styles")
        {
            if (!Designs.TextStyles(settings.Design)) return VoicePreference.Error("Text styles are available in Fluent.");
            var styles = TextStyleRules.Normalize(settings.TextStyles);
            var scale = settings.TextScale;
            return new("Reset all text to default",
                s => s.TextScale == scale && s.TextStyles.Count == styles.Count &&
                    styles.All(kv => s.TextStyles.TryGetValue(kv.Key, out var t) && kv.Value == t)
                    ? s with { TextStyles = new(), TextScale = 100 } : null,
                s => s.TextScale == 100 && s.TextStyles.Count == 0 ? s with { TextStyles = styles, TextScale = scale } : null,
                Restyle: true);
        }
        if (key.Length == 0 || value.Length == 0) return null;
        var invalid = VoicePreference.Error("That choice isn't available. Choose a value shown in Settings.");
        VoicePreference? Pick<T>(T target, Func<AppSettings, T> read, Func<AppSettings, T, AppSettings> write,
            bool fluent = false, bool restyle = false, Func<AppSettings, bool>? enabled = null, string? display = null)
        {
            bool Available(AppSettings s) => (!fluent || Designs.TextStyles(s.Design)) && (enabled?.Invoke(s) ?? true);
            return !Available(settings) ? VoicePreference.Error(fluent ? "This setting is available in Fluent." : "This option is disabled in Settings.")
                : VoicePreference.Change($"Set {key} to {display ?? value}", read(settings), target, read, write, restyle, Available);
        }
        VoicePreference? Toggle(Func<AppSettings, bool> read, Func<AppSettings, bool, AppSettings> write, bool fluent = false, bool restyle = false)
            => value is "on" or "off" ? Pick(value == "on", read, write, fluent, restyle) : invalid;
        switch (key)
        {
            case "close to tray": case "minimize to tray": case "minimise to tray": case "keep running in the notification area when the window is closed":
                return Toggle(s => s.CloseToTray, (s,v) => s with { CloseToTray = v });
            case "design": case "theme":
                var design = Designs.All.FirstOrDefault(d => value == Words(d.Name) || value == Words(d.Letter) || value == Words(d.Letter + " " + d.Name));
                return design == null ? invalid : Pick(design.Code, s => s.Design, (s,v) => s with { Design = v });
            case "buttons": case "buttons side": case "button side":
                return value is "right" or "left" ? Pick(ButtonSides.Normalize(value), s => s.ButtonsSide, (s,v) => s with { ButtonsSide = v }, true, true) : invalid;
            case "action icons":
                var mode = value switch
                {
                    "always" or "always shown" or "always visible" => ActionIconModes.Always,
                    "hover" or "on hover" or "when you point at a row" => ActionIconModes.OnHover,
                    _ => null
                };
                return mode == null ? invalid : Pick(mode, s => s.ActionIcons, (s,v) => s with { ActionIcons = v }, true);
            case "coloured text": case "text colours":
                return Toggle(s => s.ColouredText, (s,v) => s with { ColouredText = v }, true, true);
            case "text scale": case "text size": case "text size for the whole app":
                var percent = InUnit(value, "percent");
                return TextStyleRules.Scales.Contains(percent) ? Pick(percent, s => s.TextScale, (s,v) => s with { TextScale = v },
                    true, true, display: $"{percent}%") : invalid;
            case "show the day a task was added": case "show added day": case "added day":
                return Toggle(s => s.ShowAddedDay, (s,v) => s with { ShowAddedDay = v }, true);
            case "default sort for lists": case "default list sort":
                var list = TaskFind.ListSorts.FirstOrDefault(c => Words(c.Label.Split(" (")[0]) == value || Words(c.Code) == value);
                return list.Code == null ? invalid : Pick(list.Code, s => s.DefaultListSort, (s,v) => s with { DefaultListSort = v }, true);
            case "default sort for tasks": case "default task sort":
                var task = value is "as on the phone" or "phone" or "as on phone" ? "" :
                    TaskFind.TaskSorts.FirstOrDefault(c => Words(c.Label.Split(" (")[0]) == value || Words(c.Code) == value).Code;
                return task == null ? invalid : Pick(task, s => s.DefaultTaskSort, (s,v) => s with { DefaultTaskSort = v }, true);
            case "include bought items": case "bought items":
                return Toggle(s => s.ShareIncludeDone, (s,v) => s with { ShareIncludeDone = v });
            case "quantity": case "quantity and type": case "quantity type": case "include quantity":
                return Toggle(s => s.ShareIncludeQty, (s,v) => s with { ShareIncludeQty = v });
            case "urgent tag": case "urgent on urgent items":
                return Toggle(s => s.ShareUrgentTag, (s,v) => s with { ShareUrgentTag = v });
            case "bought tag": case "bought on bought items":
                return Toggle(s => s.ShareBoughtTag, (s,v) => s with { ShareBoughtTag = v });
            case "share heading suffix": case "text after the list name":
                return Pick(value switch { "none" => "", "colon" => ":", "colon dash" => ":-", _ => value },
                    s => s.ShareHeadingSuffix, (s,v) => s with { ShareHeadingSuffix = v });
            case "show status after each task": case "task status":
                return Toggle(s => s.TaskShareStatus, (s,v) => s with { TaskShareStatus = v });
            case "list name on top": case "share heading":
                return Toggle(s => s.TaskShareHeading, (s,v) => s with { TaskShareHeading = v });
            case "number the lines": case "line numbers":
                return Toggle(s => s.TaskShareNumbers, (s,v) => s with { TaskShareNumbers = v });
            case "popup layout": case "reminder popup layout":
                var layout = value switch
                {
                    "a" or "row" or "dismiss in the action row" => PopupLayouts.Row,
                    "b" or "split" or "split footer" => PopupLayouts.Split,
                    _ => null
                };
                return layout == null ? invalid : Pick(layout, s => s.PopupLayout, (s,v) => s with { PopupLayout = v });
            case "startup popups": case "show reminder popups when windows starts": case "startup reminder popups":
                return Toggle(s => s.StartupPopups, (s,v) => s with { StartupPopups = v });
            case "startup mode": case "startup popup mode": case "how to show them":
                var startup = StartupAlerts.Modes.FirstOrDefault(m => Words(m.Label) == value || Words(m.Code) == value);
                return startup == null ? invalid : Pick(startup.Code, s => s.StartupPopupMode, (s,v) => s with { StartupPopupMode = v }, enabled:s => s.StartupPopups);
            case "startup delay": case "wait after sign in":
                var minutes = value == "right away" ? 0 : InUnit(value, "minutes?|mins?");
                return StartupAlerts.DelayChoices.Contains(minutes) ? Pick(minutes, s => s.StartupDelayMinutes, (s,v) => s with { StartupDelayMinutes = v },
                    enabled:s => s.StartupPopups, display: StartupAlerts.DelayLabel(minutes)) : invalid;
            case "most popups at once": case "maximum popups": case "max popups":
                var count = InUnit(value, "popups?");
                return StartupAlerts.MaxChoices.Contains(count) ? Pick(count, s => s.StartupMaxPopups, (s,v) => s with { StartupMaxPopups = v },
                    enabled:s => s.StartupPopups && s.StartupPopupMode == StartupAlerts.Each, display: count == 1 ? "1 popup" : $"{count} popups") : invalid;
            case "auto update": case "auto updates": case "automatic updates": case "automatic update checks":
                return Toggle(s => s.UpdateAutoCheck, (s,v) => s with { UpdateAutoCheck = v });
            case "include beta updates": case "beta updates":
                return Toggle(s => s.UpdateBeta, (s,v) => s with { UpdateBeta = v });
            case "voice control": case "voice commands": case "voice":
                return Toggle(s => s.VoiceEnabled, (s,v) => s with { VoiceEnabled = v });
            case "undo time": case "voice undo": case "voice undo time": case "undo timer":
                var seconds = InUnit(value, "seconds?|secs?|s");
                return UndoTimes.Contains(seconds) ? Pick(seconds, s => s.VoiceUndoSeconds, (s,v) => s with { VoiceUndoSeconds = v },
                    display: $"{seconds} seconds") : invalid;
            case "popup corner": case "voice popup": case "voice popup corner": case "undo corner": case "undo popup":
                var corner = Corners.FirstOrDefault(c => Words(c.Label) == value).Code;
                return corner == null ? invalid : Pick(corner, s => s.VoiceCorner, (s,v) => s with { VoiceCorner = v });
            case "correct spelling": case "spelling": case "spelling correction":
                return Toggle(s => s.CorrectSpelling, (s,v) => s with { CorrectSpelling = v });
            case "grammar": case "fix simple grammar": case "simple grammar":
                return Toggle(s => s.CorrectGrammar, (s,v) => s with { CorrectGrammar = v });
            case "time format": case "ring time": case "snooze length": case "done delay": case "visible tabs":
            case "count badges": case "card details": case "delete style": case "auto clear": case "ring length":
            case "move to done delay": case "auto clear done items": case "medium tag": case "call card details":
            case "date only items ring at": case "new items due date": case "new item opens on": case "alerts":
                return VoicePreference.Error("This setting follows your phone. Change it in Remindly on Android.");
            default:
                return Style(key, value, settings, fonts);
        }
    }

    private static VoicePreference? Style(string key, string value, AppSettings settings, Func<IEnumerable<string>>? fonts)
    {
        foreach (var part in TextStyleRules.Parts)
        {
            var label = Words(part.Label.Split(" (")[0]);
            var field = key.StartsWith(label + " ", StringComparison.Ordinal) ? key[(label.Length + 1)..]
                : key.EndsWith(" for " + label, StringComparison.Ordinal) ? key[..^(label.Length + 5)] : "";
            if (field is not ("size" or "font size" or "colour" or "bold" or "font")) continue;
            if (!Designs.TextStyles(settings.Design)) return VoicePreference.Error("Text styles are available in Fluent.");
            TextStyle Current(AppSettings s) => TextStyleRules.Of(s.TextStyles, part.Code);
            VoicePreference Change<T>(T after, Func<TextStyle, T> read, Func<TextStyle, T, TextStyle> write, string? display = null) =>
                VoicePreference.Change($"Set {key} to {display ?? value}", read(Current(settings)), after,
                    s => read(Current(s)), (s, v) => s with { TextStyles = TextStyleRules.With(s.TextStyles, part.Code, write(Current(s), v)) },
                    restyle: true, enabled: s => Designs.TextStyles(s.Design));

            switch (field)
            {
                case "bold" when value is "on" or "off" or "default":
                    return Change<bool?>(value == "default" ? null : value == "on", t => t.Bold, (t, v) => t with { Bold = v });
                case "size": case "font size":
                    var size = InUnit(value, "pixels?|px");
                    if (value == "default" || TextStyleRules.Sizes.Contains(size))
                        return Change<int?>(value == "default" ? null : size, t => t.Size, (t, v) => t with { Size = v },
                            value == "default" ? "default" : $"{size} pixels");
                    break;
                case "colour":
                    var colour = value == "default" ? "" : TextStyleRules.Colours.FirstOrDefault(c => Words(c.Label.Split(" (")[0]) == value).Code;
                    if (colour != null)
                        return Change<string?>(colour == "" ? null : colour, t => t.Colour, (t, v) => t with { Colour = v });
                    break;
                case "font":
                    var useDefault = value is "default" or "design font";
                    var font = useDefault ? null : (fonts?.Invoke() ?? TextStyleRules.SuggestedFonts).FirstOrDefault(f => Words(f) == value);
                    if (useDefault || font != null)
                        return Change(font, t => t.Font, (t, v) => t with { Font = v });
                    break;
            }
            return VoicePreference.Error("Choose an available text style for " + part.Label + ".");
        }
        return null;
    }
}

/// <summary>Only explicit dictionary commands opt a word into sync. Never add a whole dictation accidentally.</summary>
public sealed record VoiceWord(string Text, bool Remove)
{
    public static VoiceWord? Parse(string text)
    {
        var match = Regex.Match(text.Trim().TrimEnd('.', ',', '!', '?'),
            @"^(?:please )?(add|remove) (?:the word )?(.+?) (to|from) (?:(?:my|the) )?(?:personal )?dictionary$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        bool remove = match.Groups[1].Value.Equals("remove", StringComparison.OrdinalIgnoreCase);
        return remove == match.Groups[3].Value.Equals("from", StringComparison.OrdinalIgnoreCase)
            ? new(match.Groups[2].Value.Trim(), remove) : null;
    }

    public PersonalWord? Find(IEnumerable<PersonalWord> words) => PersonalDictionary.Merge(words)
        .Find(w => w.Word.Normalize().Equals(Text.Normalize(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Bind a version request to exactly the requested version and direction. Never pick a different release.</summary>
public sealed record VoiceVersion(bool Older, string? Version)
{
    public static VoiceVersion? Parse(string spoken)
    {
        var text = spoken.ToLowerInvariant().Trim().TrimEnd('.', ',', '?', '!');
        if (text.StartsWith("please ", StringComparison.Ordinal)) text = text[7..];
        var match = Regex.Match(text, @"^(update|upgrade|downgrade)(?: remindly)?(?: to (?:version )?v?(.+))?$");
        if (!match.Success) return null;
        var version = match.Groups[2].Value.Replace(" point ", ".").Replace(" dot ", ".");
        version = Regex.Replace(version, @"\s*\.\s*", ".");
        version = Regex.Replace(version, @"\b[a-z]+(?:[ -][a-z]+)?\b", m =>
        {
            int number = VoicePreferences.Number(m.Value.Replace('-', ' '));
            return number >= 0 ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : m.Value;
        });
        version = Regex.Replace(version, @"[- ]beta[ ]?(\d{1,3})$", m => "-beta" + m.Groups[1].Value.PadLeft(3, '0'));
        // Invalid version text cannot turn an edit like “Update Pay rent to Friday” into an installer request.
        if (version.Length > 0 && !Regex.IsMatch(version, @"^\d{1,3}\.\d{1,2}\.\d{1,2}(?:-beta(?:\d{3}|\.\d{1,8}\.\d{1,8}))?$"))
            return null;
        return new(match.Groups[1].Value == "downgrade", version.Length == 0 ? null : version);
    }

    public ReleaseInfo? Exact(IEnumerable<ReleaseInfo> catalog, string current, bool allowBeta)
        => Version == null ? null : VersionWindows.Side(catalog, current, Older)
            .FirstOrDefault(r => (allowBeta || !r.IsBeta) && string.Equals(r.DisplayVersion, Version, StringComparison.OrdinalIgnoreCase));
}
