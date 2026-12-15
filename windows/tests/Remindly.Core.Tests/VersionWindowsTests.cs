using Remindly.Core.Updates;
using Xunit;

namespace Remindly.Core.Tests;

public class VersionWindowsTests
{
    private static ReleaseInfo R(string version)
    {
        var v = UpdateLogic.ParseVersion(version)!;
        var zip = new ReleaseAsset(UpdateLogic.ZipName(v), "https://example.invalid/" + version + ".zip", 1);
        var sha = new ReleaseAsset(zip.Name + ".sha256", "https://example.invalid/" + version + ".zip.sha256", 1);
        return new ReleaseInfo(v, "v" + version, "Remindly " + version, "https://example.invalid", null, version.Contains("-beta"), [zip, sha]);
    }

    private static readonly ReleaseInfo[] Feed =
    [
        R("2.24.0"), R("2.24.0-beta007"), R("2.24.0-beta006"), R("2.23.0"), R("2.23.0-beta009"),
        R("2.22.0"), R("2.22.0-beta013"), R("2.22.0-beta012"), R("2.21.0"),
    ];

    private static string[] V(IEnumerable<ReleaseInfo> list) => list.Select(r => r.DisplayVersion).ToArray();

    [Fact]
    public void Three_filters_have_the_approved_names()
    {
        Assert.Equal(["All", "Release", "Beta"], VersionWindows.Filters);
    }

    [Fact]
    public void Newer_versions_first_older_below_and_the_current_one_in_neither()
    {
        Assert.Equal(["2.24.0", "2.24.0-beta007", "2.24.0-beta006"], V(VersionWindows.Side(Feed, "2.23.0", older: false)));
        Assert.Equal(["2.23.0-beta009", "2.22.0", "2.22.0-beta013", "2.22.0-beta012", "2.21.0"], V(VersionWindows.Side(Feed, "2.23.0", older: true)));
    }

    [Fact]
    public void A_filter_works_on_both_parts_the_same_way()
    {
        var newer = VersionWindows.Side(Feed, "2.23.0", false);
        var older = VersionWindows.Side(Feed, "2.23.0", true);
        Assert.Equal(["2.24.0"], V(VersionWindows.Apply(newer, 1)));
        Assert.Equal(["2.22.0", "2.21.0"], V(VersionWindows.Apply(older, 1)));
        Assert.Equal(["2.24.0-beta007", "2.24.0-beta006"], V(VersionWindows.Apply(newer, 2)));
        Assert.Equal(["2.23.0-beta009", "2.22.0-beta013", "2.22.0-beta012"], V(VersionWindows.Apply(older, 2)));
        Assert.Equal(8, VersionWindows.Count(newer, older, 0));
        Assert.Equal(3, VersionWindows.Count(newer, older, 1));
        Assert.Equal(5, VersionWindows.Count(newer, older, 2));
        Assert.Equal("Beta  5", VersionWindows.FilterText(VersionWindows.Filters[2], VersionWindows.Count(newer, older, 2)));
    }

    [Fact]
    public void The_newest_newer_release_is_selected_and_never_an_older_version()
    {
        var newer = VersionWindows.Side(Feed, "2.22.0", false);
        var older = VersionWindows.Side(Feed, "2.22.0", true);
        Assert.Equal("2.24.0", VersionWindows.Preselect(newer, older)!.DisplayVersion);
        Assert.True(VersionWindows.IsLatest(newer, newer[0]));
        Assert.False(VersionWindows.IsLatest(newer, newer[3]));
        Assert.DoesNotContain(older, r => VersionWindows.IsLatest(newer, r));
        Assert.Equal("2.24.0-beta007", VersionWindows.Preselect(VersionWindows.Apply(newer, 2), VersionWindows.Apply(older, 2))!.DisplayVersion);
        // Nothing newer: nothing is selected, although older versions are listed.
        Assert.Null(VersionWindows.Preselect([], older));
        // A version the user chose stays chosen while it is shown, an older one too.
        Assert.Equal("2.23.0", VersionWindows.Preselect(newer, older, "2.23.0")!.DisplayVersion);
        Assert.Equal("2.21.0", VersionWindows.Preselect(newer, older, "2.21.0")!.DisplayVersion);
        // Hidden by the filter: back to the newest release.
        Assert.Equal("2.24.0", VersionWindows.Preselect(VersionWindows.Apply(newer, 1), VersionWindows.Apply(older, 1), "2.22.0-beta013")!.DisplayVersion);
    }

    [Fact]
    public void Questions_and_texts()
    {
        Assert.Null(VersionWindows.Question("2.23.0", R("2.24.0"), false));
        Assert.StartsWith("Install test version v2.24.0-beta007?", VersionWindows.Question("2.23.0", R("2.24.0-beta007"), false));
        Assert.StartsWith("Downgrade Remindly from v2.24.0 to v2.22.0?", VersionWindows.Question("2.24.0", R("2.22.0"), true));
        Assert.Equal("Remindly · Update or downgrade", VersionWindows.Title);
        Assert.Equal("Update or downgrade Remindly", VersionWindows.Heading);
        Assert.Equal("Newest first. The tag on each line says new, current or old.", VersionWindows.Lead);
        Assert.Equal("Update to v2.24.0", VersionWindows.Action(R("2.24.0"), false));
        Assert.Equal("Downgrade to v2.22.0", VersionWindows.Action(R("2.22.0"), true));
        Assert.Equal("Choose a version", VersionWindows.Action(null, false));
        Assert.Equal("Remindly is up to date. There is no newer version.", VersionWindows.Empty(false, 0));
        Assert.Equal("There is no newer beta version.", VersionWindows.Empty(false, 2));
        Assert.Equal("There is no older release to go back to.", VersionWindows.Empty(true, 1));
        Assert.Equal("There is no older beta version to go back to.", VersionWindows.Empty(true, 2));
        Assert.Equal("New · v2.24.0 · Release · Latest", VersionWindows.Line(R("2.24.0"), older: false, latest: true));
        Assert.Equal("New · v2.24.0-beta007 · Beta", VersionWindows.Line(R("2.24.0-beta007"), older: false, latest: false));
        Assert.Equal("Old · v2.22.0 · Release", VersionWindows.Line(R("2.22.0"), older: true, latest: false));
        Assert.Equal("Current · v2.23.0 · Release", VersionWindows.CurrentLine("2.23.0"));
        Assert.Equal("Current · v2.24.0-beta007 · Beta", VersionWindows.CurrentLine("2.24.0-beta007"));
        Assert.Equal("Remindly · Downgrade", VersionWindows.QuestionTitle(true));
    }

    [Fact]
    public void One_list_with_two_tags_on_every_line()
    {
        // Krishna, 12 Dec 2026 (design UD2 revision 4, option B): one list, newest first, tags New / Current / Old
        // and Release / Beta. Keep these words exactly.
        Assert.Equal(["New", "Current", "Old"], new[] { VersionWindows.NewTag, VersionWindows.CurrentTag, VersionWindows.OldTag });
        Assert.Equal("New", VersionWindows.Tag(older: false));
        Assert.Equal("Old", VersionWindows.Tag(older: true));
        Assert.Equal("Release", VersionWindows.ChannelTag(beta: false));
        Assert.Equal("Beta", VersionWindows.ChannelTag(beta: true));

        // The window builds its list in exactly this order: newer, the current version, older.
        var newer = VersionWindows.Side(Feed, "2.23.0", older: false);
        var older = VersionWindows.Side(Feed, "2.23.0", older: true);
        var list = newer.Select(r => r.DisplayVersion).Append("2.23.0").Concat(older.Select(r => r.DisplayVersion)).ToArray();
        Assert.Equal(["2.24.0", "2.24.0-beta007", "2.24.0-beta006", "2.23.0", "2.23.0-beta009", "2.22.0", "2.22.0-beta013", "2.22.0-beta012", "2.21.0"], list);
        // The current version is never one of the choices; it gets its own line.
        Assert.DoesNotContain(newer.Concat(older), r => r.DisplayVersion == "2.23.0");
    }

    [Fact]
    public void The_current_line_can_be_selected_for_its_notes_but_the_main_button_is_off()
    {
        Assert.Equal("Current version", VersionWindows.Action(null, older: false, currentSelected: true));
        Assert.StartsWith("This is the version you have now.", VersionWindows.Status(null, false, 3, 5, currentSelected: true));
        // With nothing newer no version is chosen for the user; the window then selects the current version's line.
        Assert.Null(VersionWindows.Preselect([], VersionWindows.Side(Feed, "2.24.0", older: true)));
        // Its notes: its own release page when the feed lists it, else the page of its tag.
        Assert.Equal(UpdateLogic.RepoUrl + "/releases/tag/v2.23.0", VersionWindows.CurrentPage(Feed, "2.23.0"));
        Assert.Equal(UpdateLogic.RepoUrl + "/releases/tag/v9.9.9", VersionWindows.CurrentPage(Feed, "9.9.9"));
    }

    [Fact]
    public void The_status_line_says_what_the_button_will_do()
    {
        Assert.Equal("", VersionWindows.Status(null, false, 0, 0));
        Assert.Equal("3 newer and 5 older listed. Choose a version.", VersionWindows.Status(null, false, 3, 5));
        Assert.StartsWith("A release installs without a question.", VersionWindows.Status(R("2.24.0"), false, 3, 5));
        Assert.StartsWith("A beta asks one question", VersionWindows.Status(R("2.24.0-beta007"), false, 3, 5));
        Assert.StartsWith("Downgrading always asks first.", VersionWindows.Status(R("2.22.0"), true, 3, 5));
    }

    [Fact]
    public void Whats_changed_opens_the_release_page_on_GitHub()
    {
        Assert.Equal("What's changed", VersionWindows.ChangedLink);
        // The feed's own link is used when it is a release page on github.com; anything else gives the page of the tag.
        Assert.Equal(UpdateLogic.RepoUrl + "/releases/tag/v2.24.0", VersionWindows.Page(R("2.24.0")));
        var own = R("2.24.0") with { HtmlUrl = "https://github.com/krishnabhunia/Remindly-App/releases/tag/v2.24.0" };
        Assert.Equal(own.HtmlUrl, VersionWindows.Page(own));
        Assert.Equal(UpdateLogic.RepoUrl + "/releases/tag/v2.23.0", VersionWindows.ReleasePage("2.23.0"));
        // The current version: its release when the catalogue has it, else the page of its tag.
        Assert.Equal(own.HtmlUrl, VersionWindows.CurrentPage([own], "2.24.0"));
        Assert.Equal(UpdateLogic.RepoUrl + "/releases/tag/v9.9.9", VersionWindows.CurrentPage(Feed, "9.9.9"));
    }
}
