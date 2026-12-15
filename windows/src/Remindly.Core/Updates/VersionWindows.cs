namespace Remindly.Core.Updates;

/// <summary>
/// Updating and downgrading share one window with ONE list (Krishna, 12 Dec 2026, design UD2 revision 4, option B;
/// it replaces revision 2 option B of 2.31.0, which he did not want). Newest first: the new versions are on top, the
/// current version is in its place and the old versions are below. Nothing folds and there are no headings: two
/// tags on every line say what it is, New / Current / Old and Release / Beta. Three filters work on the whole list.
/// Every word of the window is here so it can be tested without WPF.
/// </summary>
public static class VersionWindows
{
    /// <summary>The three filters, for the whole list. Keep the names exactly.</summary>
    public static readonly IReadOnlyList<string> Filters = ["All", "Release", "Beta"];

    public const string Title = "Remindly · Update or downgrade";
    public const string Heading = "Update or downgrade Remindly";
    /// <summary>The line above the filters.</summary>
    public const string Lead = "Newest first. The tag on each line says new, current or old.";
    /// <summary>The first tag of a line. Keep these three words exactly.</summary>
    public const string NewTag = "New";
    public const string CurrentTag = "Current";
    public const string OldTag = "Old";
    /// <summary>The one button at the bottom left: it opens the release notes of the selected line.</summary>
    public const string ChangedLink = "What's changed";
    /// <summary>The main button while the current version's own line is selected.</summary>
    public const string CurrentAction = "Current version";

    /// <summary>The first tag of a newer or an older version's line: New or Old.</summary>
    public static string Tag(bool older) => older ? OldTag : NewTag;

    /// <summary>The second tag of every line: Release or Beta.</summary>
    public static string ChannelTag(bool beta) => beta ? "Beta" : "Release";

    /// <summary>Only the newer (or only the older) installable Windows versions, newest first.</summary>
    public static IReadOnlyList<ReleaseInfo> Side(IEnumerable<ReleaseInfo> releases, string current, bool older) =>
        UpdateLogic.SelectVersions(releases, current, older)
            .GroupBy(r => r.DisplayVersion, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

    /// <summary>Filter 0 is everything, 1 = releases, 2 = betas; the same for the newer and the older versions.</summary>
    public static IReadOnlyList<ReleaseInfo> Apply(IReadOnlyList<ReleaseInfo> side, int filter)
    {
        if (filter <= 0) return side;
        var betas = filter == 2;
        return side.Where(r => r.IsBeta == betas).ToList();
    }

    /// <summary>How many versions a filter shows, newer and older together. The current version is never counted.</summary>
    public static int Count(IReadOnlyList<ReleaseInfo> newer, IReadOnlyList<ReleaseInfo> older, int filter) =>
        Apply(newer, filter).Count + Apply(older, filter).Count;

    /// <summary>
    /// <paramref name="keep"/> while it is shown (newer or older); else the newest release among the newer versions,
    /// else the newest newer line. An older version is never selected for the user: when this returns null the
    /// window selects the current version's own line.
    /// </summary>
    public static ReleaseInfo? Preselect(IReadOnlyList<ReleaseInfo> newerShown, IReadOnlyList<ReleaseInfo> olderShown, string? keep = null) =>
        (keep is null ? null : newerShown.Concat(olderShown).FirstOrDefault(r => string.Equals(r.DisplayVersion, keep, StringComparison.OrdinalIgnoreCase)))
        ?? newerShown.FirstOrDefault(r => !r.IsBeta) ?? newerShown.FirstOrDefault();

    /// <summary>The newest release among the newer versions; nothing is "latest" among older versions.</summary>
    public static bool IsLatest(IReadOnlyList<ReleaseInfo> newer, ReleaseInfo r) =>
        !r.IsBeta && ReferenceEquals(newer.FirstOrDefault(x => !x.IsBeta), r);

    /// <summary>The words of one line, as a screen reader says them: "New · v2.31.0 · Release · Latest".</summary>
    public static string Line(ReleaseInfo r, bool older, bool latest) =>
        $"{Tag(older)} · v{r.DisplayVersion} · {ChannelTag(r.IsBeta)}" + (latest ? " · Latest" : "");

    /// <summary>The words of the current version's own line: "Current · v2.29.0 · Release".</summary>
    public static string CurrentLine(string current) => $"{CurrentTag} · v{current} · {ChannelTag(UpdateLogic.IsBetaVersion(current))}";

    /// <summary>
    /// The main button: it updates or downgrades, following the selected line. On the current version's own line
    /// it is off and says so.
    /// </summary>
    public static string Action(ReleaseInfo? r, bool older, bool currentSelected = false) =>
        currentSelected ? CurrentAction : r is null ? "Choose a version" : (older ? "Downgrade to v" : "Update to v") + r.DisplayVersion;

    public static string FilterText(string label, int count) => $"{label}  {count}";

    public static string Empty(bool older, int filter) => older
        ? filter switch { 1 => "There is no older release to go back to.", 2 => "There is no older beta version to go back to.", _ => "There is no older version to go back to." }
        : filter switch { 1 => "There is no newer release.", 2 => "There is no newer beta version.", _ => "Remindly is up to date. There is no newer version." };

    /// <summary>The line under the list: what pressing the button will do for the selected version.</summary>
    /// <param name="currentSelected">True while the current version's own line is the selected one.</param>
    public static string Status(ReleaseInfo? selected, bool older, int newerShown, int olderShown, bool currentSelected = false)
    {
        if (currentSelected) return CurrentStatus;
        if (selected is null) return newerShown + olderShown == 0 ? "" : $"{newerShown} newer and {olderShown} older listed. Choose a version.";
        if (older) return DowngradeWarning;
        return selected.IsBeta
            ? "A beta asks one question before it installs. The download is checked against its SHA-256 first."
            : "A release installs without a question. The download is checked against its SHA-256 before it is installed.";
    }

    public const string CurrentStatus = "This is the version you have now. Choose a newer or an older version to change it.";

    public const string DowngradeWarning =
        "Downgrading always asks first. A backup of your data is saved, and settings made only in newer versions may not carry back.";

    /// <summary>The page of one version on GitHub (its notes), built from its tag. Used when the feed gave no page.</summary>
    public static string ReleasePage(string version) => UpdateLogic.RepoUrl + "/releases/tag/v" + Uri.EscapeDataString(version);

    /// <summary>The page "What's changed" opens: the release's own page when GitHub gave one on github.com, else the page of its tag.</summary>
    public static string Page(ReleaseInfo release) =>
        release.HtmlUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) && release.HtmlUrl.Contains("/releases/tag/", StringComparison.OrdinalIgnoreCase)
            ? release.HtmlUrl
            : UpdateLogic.RepoUrl + "/releases/tag/" + Uri.EscapeDataString(release.TagName);

    /// <summary>The page of the current version: its release in the catalogue when it is there, else the page of its tag.</summary>
    public static string CurrentPage(IEnumerable<ReleaseInfo> catalog, string current) =>
        catalog.FirstOrDefault(r => string.Equals(r.DisplayVersion, current, StringComparison.OrdinalIgnoreCase)) is { } mine ? Page(mine) : ReleasePage(current);

    /// <summary>The title of the question's box.</summary>
    public static string QuestionTitle(bool older) => older ? "Remindly · Downgrade" : "Remindly · Update";

    /// <summary>A release update goes straight in; a beta and every downgrade ask first.</summary>
    public static string? Question(string current, ReleaseInfo chosen, bool older)
    {
        if (older)
            return $"Downgrade Remindly from v{current} to v{chosen.DisplayVersion}?\n\n" +
                   "A backup of your data is saved first.\n" +
                   "Settings made only in newer versions may not carry back.\n" +
                   "Automatic update checks pause, so Remindly does not update straight back.";
        if (chosen.IsBeta)
            return $"Install test version v{chosen.DisplayVersion}?\n\n" +
                   "Beta versions are test builds from an open pull request and can hold unfinished work.\n" +
                   "A release version installs without this question.";
        return null;
    }
}
