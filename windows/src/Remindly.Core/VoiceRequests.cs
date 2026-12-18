using System.Globalization;
using System.Text.RegularExpressions;

namespace Remindly.Core;

public enum VoiceActionKind
{
    Unknown, Add, Search, RenameTask, DeleteTask, Done, Active, MoveTask, SetDate, RemoveDate,
    NewList, RenameList, DeleteList, ResetList, RestoreTask, RestoreList, Open, Sort, Filter, Setting,
    DeleteForever, EmptyBin, CheckUpdates, Update, Downgrade, SignOut, UndoLast, UndoAll, Help,
}

public sealed record VoiceRequest(VoiceActionKind Kind, string Heard, string Target = "", string Value = "",
    long? ListId = null, bool Recursive = false, string? Problem = null)
{
    public bool Held => Kind is VoiceActionKind.DeleteForever or VoiceActionKind.EmptyBin or VoiceActionKind.Update
        or VoiceActionKind.Downgrade or VoiceActionKind.SignOut;
}

/// <summary>Strict, offline English command grammar. Resolution against current data happens again before execution.</summary>
public static class VoiceRequests
{
    public const string Help = "Add pay rent to Home; search for rent; rename task pay rent to pay electricity; " +
        "mark pay rent done; mark pay rent active; move pay rent to Work; set date of pay rent to tomorrow; " +
        "remove date from pay rent; new normal list Home; new recursive list Daily; rename list Home to Personal; " +
        "delete list Home; reset list Daily; restore task pay rent; open list Home; open settings; " +
        "sort tasks by name; filter tasks active; turn coloured text off; set text size to 110; " +
        "check for updates; update app; downgrade; sign out; empty bin; delete pay rent forever; undo last; undo all.";

    public static VoiceRequest Parse(string? input, VoiceMode mode, IEnumerable<TaskList>? lists)
    {
        var said = Clean(input);
        if (said.Length == 0 || said.Length > 2048) return Unknown(said, "Say one short command at a time.");
        if (mode == VoiceMode.Search)
        {
            var parsed = VoiceCommands.Parse(said, mode, lists);
            return parsed.Kind == VoiceKind.Search ? new(VoiceActionKind.Search, said, parsed.Text) : Unknown(said);
        }
        if (mode == VoiceMode.Add) return Add(said, lists);
        var lower = said.ToLowerInvariant();
        if (lower is "undo" or "undo last" or "undo last command" or "cancel last") return new(VoiceActionKind.UndoLast, said);
        if (lower is "undo all" or "cancel all commands") return new(VoiceActionKind.UndoAll, said);
        if (lower is "help" or "voice help" or "what can i say") return new(VoiceActionKind.Help, said);
        if (lower is "empty bin" or "empty the bin") return new(VoiceActionKind.EmptyBin, said);
        if (lower is "check for updates" or "check updates") return new(VoiceActionKind.CheckUpdates, said);
        if (lower is "update" or "update app" or "update remindly" or "install update") return new(VoiceActionKind.Update, said);
        if (lower is "downgrade" or "downgrade app" or "downgrade remindly") return new(VoiceActionKind.Downgrade, said);
        if (lower is "sign out" or "log out") return new(VoiceActionKind.SignOut, said);

        VoiceRequest? Match(string pattern, VoiceActionKind kind, bool recursive = false)
        {
            var m = Regex.Match(said, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            if (!m.Success) return null;
            string Part(string name) => Clean(m.Groups[name].Value).Trim('"', '“', '”');
            return new VoiceRequest(kind, said, Part("target"), Part("value"), Recursive: recursive);
        }

        var request = Match(@"^new recursive list (?<target>.+)$", VoiceActionKind.NewList, true)
            ?? Match(@"^(?:new|create)(?: normal)? list (?<target>.+)$", VoiceActionKind.NewList)
            ?? Match(@"^rename list (?<target>.+?) to (?<value>.+)$", VoiceActionKind.RenameList)
            ?? Match(@"^delete list (?<target>.+)$", VoiceActionKind.DeleteList)
            ?? Match(@"^reset(?: recursive)? list (?<target>.+)$", VoiceActionKind.ResetList)
            ?? Match(@"^restore list (?<target>.+)$", VoiceActionKind.RestoreList)
            ?? Match(@"^restore(?: task)? (?<target>.+)$", VoiceActionKind.RestoreTask)
            ?? Match(@"^(?:rename|edit)(?: task)? (?<target>.+?) to (?<value>.+)$", VoiceActionKind.RenameTask)
            ?? Match(@"^(?:mark|set)(?: task)? (?<target>.+?) (?:as )?done$", VoiceActionKind.Done)
            ?? Match(@"^complete(?: task)? (?<target>.+)$", VoiceActionKind.Done)
            ?? Match(@"^(?:mark|set)(?: task)? (?<target>.+?) (?:as )?active$", VoiceActionKind.Active)
            ?? Match(@"^move(?: task)? (?<target>.+?) to (?:list )?(?<value>.+)$", VoiceActionKind.MoveTask)
            ?? Match(@"^(?:set|change)(?: the)? date (?:of|for)(?: task)? (?<target>.+?) to (?<value>.+)$", VoiceActionKind.SetDate)
            ?? Match(@"^(?:remove|clear)(?: the)? date (?:from|of|for)(?: task)? (?<target>.+)$", VoiceActionKind.RemoveDate)
            ?? Match(@"^delete(?: task)? (?<target>.+?) forever$", VoiceActionKind.DeleteForever)
            ?? Match(@"^permanently delete(?: task)? (?<target>.+)$", VoiceActionKind.DeleteForever)
            ?? Match(@"^delete(?: task)? (?<target>.+)$", VoiceActionKind.DeleteTask)
            ?? Match(@"^open (?<target>.+)$", VoiceActionKind.Open)
            ?? Match(@"^sort (?<target>tasks|lists) by (?<value>.+)$", VoiceActionKind.Sort)
            ?? Match(@"^filter (?<target>tasks|lists) (?<value>.+)$", VoiceActionKind.Filter)
            ?? Match(@"^turn (?<value>on|off) (?<target>.+)$", VoiceActionKind.Setting)
            ?? Match(@"^turn (?<target>.+?) (?<value>on|off)$", VoiceActionKind.Setting)
            ?? Match(@"^set (?<target>.+?) to (?<value>.+)$", VoiceActionKind.Setting);
        if (request != null) return request;
        var basic = VoiceCommands.Parse(said, VoiceMode.Command, lists);
        return basic.Kind switch
        {
            VoiceKind.Add => Add(said, lists),
            VoiceKind.Search => new VoiceRequest(VoiceActionKind.Search, said, basic.Text),
            _ => Unknown(said),
        };
    }

    private static VoiceRequest Add(string said, IEnumerable<TaskList>? lists)
    {
        var live = TaskLists.Live(lists);
        var basic = VoiceCommands.Parse(said, VoiceMode.Add, live);
        if (basic.Kind != VoiceKind.Add) return Unknown(said, "A task needs a title.");
        if (basic.ListName != null && live.Count(l => Key(l.Name) == Key(basic.ListName)) > 1)
            return Unknown(said, "More than one list has that name. Rename one before using it in a voice command.");
        // An explicit 'to/in list …' must never quietly become part of a task title when the list is missing.
        if (basic.ListName == null && Regex.IsMatch(said, @"\s(?:to|in|into)\s+(?:the\s+)?list\s+\S",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
            return Unknown(said, "That destination list was not found. No task was added.");
        return new VoiceRequest(VoiceActionKind.Add, said, basic.Text, basic.ListName ?? TaskLists.PendingName, basic.ListId);
    }

    public static string Preview(VoiceRequest request) => request.Kind switch
    {
        VoiceActionKind.Add => $"Will add “{request.Target}” to {request.Value}.",
        VoiceActionKind.Search => $"Will search for “{request.Target}”.",
        VoiceActionKind.RenameTask => $"Will rename task “{request.Target}” to “{request.Value}”.",
        VoiceActionKind.DeleteTask => $"Will move task “{request.Target}” to the Bin.",
        VoiceActionKind.Done => $"Will mark “{request.Target}” done.",
        VoiceActionKind.Active => $"Will mark “{request.Target}” active.",
        VoiceActionKind.MoveTask => $"Will move “{request.Target}” to “{request.Value}”.",
        VoiceActionKind.SetDate => $"Will set the date of “{request.Target}” to {request.Value}.",
        VoiceActionKind.RemoveDate => $"Will remove the date from “{request.Target}”.",
        VoiceActionKind.NewList => $"Will create a {(request.Recursive ? "Recursive" : "Normal")} list named “{request.Target}”.",
        VoiceActionKind.RenameList => $"Will rename list “{request.Target}” to “{request.Value}”.",
        VoiceActionKind.DeleteList => $"Will move list “{request.Target}” and its tasks to the Bin.",
        VoiceActionKind.ResetList => $"Will reset Recursive list “{request.Target}”.",
        VoiceActionKind.RestoreTask or VoiceActionKind.RestoreList => $"Will restore “{request.Target}” from the Bin.",
        VoiceActionKind.Open => $"Will open {request.Target}.",
        VoiceActionKind.Sort => $"Will sort {request.Target} by {request.Value}.",
        VoiceActionKind.Filter => $"Will filter {request.Target}: {request.Value}.",
        VoiceActionKind.Setting => $"Will set {request.Target} to {request.Value}.",
        VoiceActionKind.DeleteForever => $"Held: permanently delete “{request.Target}” when the countdown ends.",
        VoiceActionKind.EmptyBin => "Held: permanently remove the current Bin contents when the countdown ends.",
        VoiceActionKind.CheckUpdates => "Will check for updates using the existing update window.",
        VoiceActionKind.Update => "Held: open the existing update flow when the countdown ends.",
        VoiceActionKind.Downgrade => "Held: open the existing downgrade flow when the countdown ends.",
        VoiceActionKind.SignOut => "Held: sign out of this Google account when the countdown ends. Local data stays here.",
        _ => request.Problem ?? Help,
    };

    /// <summary>Dates are local, with Indian day/month ordering; ambiguous free-form dates are not guessed.</summary>
    public static bool TryDate(string text, DateTime today, out DateTime date, out bool hasTime)
    {
        date = default;
        hasTime = false;
        var parts = Regex.Split(text.Trim(), @"\s+at\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
        if (parts.Length > 2) return false;
        var day = parts[0].Trim();
        if (day.Equals("today", StringComparison.OrdinalIgnoreCase)) date = today.Date;
        else if (day.Equals("tomorrow", StringComparison.OrdinalIgnoreCase)) date = today.Date.AddDays(1);
        else if (!DateTime.TryParseExact(day, new[] { "yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "d MMM yyyy", "d MMMM yyyy" },
            CultureInfo.GetCultureInfo("en-IN"), DateTimeStyles.AllowWhiteSpaces, out date)) return false;
        if (parts.Length == 2)
        {
            if (!DateTime.TryParseExact(parts[1].Trim(), new[] { "H:mm", "HH:mm", "h:mm tt", "h tt", "h:mmtt", "htt" },
                CultureInfo.GetCultureInfo("en-IN"), DateTimeStyles.AllowWhiteSpaces, out var time)) return false;
            date = date.Date.Add(time.TimeOfDay);
            hasTime = true;
        }
        date = DateTime.SpecifyKind(date, DateTimeKind.Local);
        return !TimeZoneInfo.Local.IsInvalidTime(date) && !TimeZoneInfo.Local.IsAmbiguousTime(date);
    }

    public static string Key(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    private static string Clean(string? value) => string.Join(' ', (value ?? "").Split((char[]?)null,
        StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', '!', '?', ';');
    private static VoiceRequest Unknown(string said, string? problem = null) => new(VoiceActionKind.Unknown, said,
        Problem: problem ?? "That command was not understood. Open “What can I say?” for examples.");
}
