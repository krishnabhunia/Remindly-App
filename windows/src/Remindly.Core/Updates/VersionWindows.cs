namespace Remindly.Core.Updates;

/// <summary>
/// Updating and downgrading share one window (Krishna, 12 Dec 2026, design UD2 revision 2, option B; it replaces the
/// two windows of design UD1). The current version is on top, the newer versions come first, the older versions
/// below, and three filters work on both parts. Every word of the window is here so it can be tested without WPF.
/// </summary>
public static class VersionWindows
{
    /// <summary>The three filters, for both parts of the window. Keep the names exactly.</summary>
    public static readonly IReadOnlyList<string> Filters = ["All", "Release", "Beta"];

    public const string Title = "Remindly · Update or downgrade";
    public const string Heading = "Update or downgrade Remindly";
    public const string CurrentBadge = "Current version";
    public const string ChangedLink = "What's changed";
    public const string CurrentLink = "What's in this version";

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
    /// else the newest newer line. An older version is never selected for the user.
    /// </summary>
    public static ReleaseInfo? Preselect(IReadOnlyList<ReleaseInfo> newerShown, IReadOnlyList<ReleaseInfo> olderShown, string? keep = null) =>
        (keep is null ? null : newerShown.Concat(olderShown).FirstOrDefault(r => string.Equals(r.DisplayVersion, keep, StringComparison.OrdinalIgnoreCase)))
        ?? newerShown.FirstOrDefault(r => !r.IsBeta) ?? newerShown.FirstOrDefault();

    /// <summary>The newest release among the newer versions; nothing is "latest" among older versions.</summary>
    public static bool IsLatest(IReadOnlyList<ReleaseInfo> newer, ReleaseInfo r) =>
        !r.IsBeta && ReferenceEquals(newer.FirstOrDefault(x => !x.IsBeta), r);

    /// <summary>The line of the current version beside its badge: "v2.29.0  ·  Release".</summary>
    public static string Current(string current) => $"v{current}  ·  {(UpdateLogic.IsBetaVersion(current) ? "Beta" : "Release")}";

    /// <summary>The heading of a part of the window; the number of versions is shown beside it.</summary>
    public static string Section(bool older) => older ? "Older versions · downgrade" : "Newer versions · update";

    public static string SectionCount(int count) => count == 1 ? "1 version" : $"{count} versions";

    public static string Line(ReleaseInfo r, bool latest) =>
        $"v{r.DisplayVersion}  ·  {(r.IsBeta ? "Beta" : "Release")}" + (latest ? "  ·  Latest" : "");

    public static string Action(ReleaseInfo? r, bool older) =>
        r is null ? "Choose a version" : (older ? "Downgrade to v" : "Update to v") + r.DisplayVersion;

    public static string FilterText(string label, int count) => $"{label}  {count}";

    public static string Empty(bool older, int filter) => older
        ? filter switch { 1 => "There is no older release to go back to.", 2 => "There is no older beta version to go back to.", _ => "There is no older version to go back to." }
        : filter switch { 1 => "There is no newer release.", 2 => "There is no newer beta version.", _ => "Remindly is up to date. There is no newer version." };

    /// <summary>The line under the lists: what pressing the button will do for the selected version.</summary>
    public static string Status(ReleaseInfo? selected, bool older, int newerShown, int olderShown)
    {
        if (selected is null) return newerShown + olderShown == 0 ? "" : $"{newerShown} newer and {olderShown} older listed. Choose a version.";
        if (older) return DowngradeWarning;
        return selected.IsBeta
            ? "A beta asks one question before it installs. The download is checked against its SHA-256 first."
            : "A release installs without a question. The download is checked against its SHA-256 before it is installed.";
    }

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
