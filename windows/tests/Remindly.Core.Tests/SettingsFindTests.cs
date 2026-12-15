using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 3, step 6: the Settings search — a name, a related word, and AND / OR / NOT.</summary>
public class SettingsFindTests
{
    private static string[] Ids(string query) => SettingsSearch.Find(query).Select(h => h.Entry.Id).ToArray();

    [Fact]
    public void A_word_finds_a_setting_by_its_name_or_by_a_related_word()
    {
        Assert.Contains("design", Ids("design"));
        // "theme" is not in the name or the description of Design: it is a related word, and the result says so.
        var theme = SettingsSearch.Find("theme").Single(h => h.Entry.Id == "design");
        Assert.Equal("Related word: theme", theme.Why);
        Assert.Equal(new[] { "design" }, Ids("theme"));
        Assert.Equal("In its name", SettingsSearch.Find("design").First(h => h.Entry.Id == "design").Why);
        // The two pages that left Settings are still found, and say where they are.
        Assert.Contains("bin", Ids("trash"));
        Assert.Contains("about", Ids("downgrade"));
        Assert.Equal("Bin — its own page in the menu", SettingsSearch.Where(SettingsSearch.Entry("bin")!));
        Assert.Equal("Settings → Appearance → Look", SettingsSearch.Where(SettingsSearch.Entry("side")!));
        // The start of a word is enough; the middle of a word is not.
        Assert.Contains("popstart", Ids("start"));
        Assert.DoesNotContain("popstart", Ids("tartup"));
        // Upper and lower case are the same.
        Assert.Equal(Ids("FONT"), Ids("font"));
    }

    [Fact]
    public void Results_found_by_their_own_words_come_before_those_found_by_a_related_word()
    {
        // "order" is in the name of neither default sort: both are found by a related word.
        // "sort" is in their names, so they are found by their own words.
        var own = SettingsSearch.Find("sort").Where(h => h.Why == "In its name").Select(h => h.Entry.Id).ToList();
        Assert.Contains("sortlists", own);
        Assert.Contains("sorttasks", own);
        Assert.All(SettingsSearch.Find("order"), h => Assert.StartsWith("Related word: order", h.Why));

        // "font" is in the description of Text styles and only a related word of Text size: Text styles comes
        // first, although Text size is above it on the page.
        var hits = SettingsSearch.Find("font");
        Assert.Equal(new[] { "textstyles", "scale" }, hits.Select(h => h.Entry.Id));
        Assert.Equal(new[] { "In its name", "Related word: font" }, hits.Select(h => h.Why));
        // Inside each group the order is the order of the tabs.
        var order = SettingsSearch.Catalogue.Select(e => e.Id).ToList();
        var places = SettingsSearch.Find("sort").Where(h => h.Why == "In its name").Select(h => order.IndexOf(h.Entry.Id)).ToList();
        Assert.Equal(places.OrderBy(i => i), places);
    }

    [Fact]
    public void Words_join_with_AND_OR_and_NOT()
    {
        // Side by side and AND mean the same: both words must be there.
        Assert.Equal(Ids("font AND size"), Ids("font size"));
        Assert.Contains("textstyles", Ids("font AND size"));
        Assert.Contains("scale", Ids("font AND size"));
        Assert.DoesNotContain("design", Ids("font AND size"));

        // OR: either side.
        var either = Ids("ring OR trash");
        Assert.Contains("phone", either);
        Assert.Contains("bin", either);

        // NOT and "-" take results away.
        Assert.Contains("popstart", Ids("popup"));
        Assert.DoesNotContain("popstart", Ids("popup NOT startup"));
        Assert.Contains("popup", Ids("popup NOT startup"));
        Assert.Equal(Ids("popup NOT startup"), Ids("popup -startup"));

        // The joining words work in lower case too, and are never looked for as words.
        Assert.Equal(Ids("ring OR trash"), Ids("ring or trash"));
        Assert.Equal(Ids("popup NOT startup"), Ids("popup not startup"));
    }

    [Fact]
    public void A_query_with_nothing_to_look_for_finds_nothing()
    {
        Assert.False(SettingsSearch.HasWords(""));
        Assert.False(SettingsSearch.HasWords("   "));
        Assert.False(SettingsSearch.HasWords("NOT popup"));
        Assert.False(SettingsSearch.HasWords("AND OR"));
        Assert.Empty(Ids("NOT popup"));
        Assert.Empty(Ids("zzzz-no-such-setting"));
        Assert.True(SettingsSearch.HasWords("popup"));
        Assert.Equal("No setting matches “zzz”", SettingsSearch.CountLabel(0, " zzz "));
        Assert.Equal("1 setting for “bin”", SettingsSearch.CountLabel(1, "bin"));
        Assert.Equal("3 settings for “font”", SettingsSearch.CountLabel(3, "font"));
    }

    [Fact]
    public void Every_setting_has_a_known_place_and_a_unique_id()
    {
        Assert.Equal(SettingsSearch.Catalogue.Length, SettingsSearch.Catalogue.Select(e => e.Id).Distinct().Count());
        foreach (var entry in SettingsSearch.Catalogue)
        {
            Assert.True(SettingsSearch.IsOwnPage(entry.Tab) || SettingsTabs.For(Designs.Fluent).Any(t => t.Code == entry.Tab), entry.Id);
            Assert.False(string.IsNullOrWhiteSpace(entry.Name));
            Assert.False(string.IsNullOrWhiteSpace(entry.Related));
            // Its own name always finds it.
            Assert.Contains(entry.Id, Ids(entry.Name.Replace(":", " ").Replace("&", " ")));
        }
        // Every tab of design A has at least one setting, and the two own pages are found too.
        Assert.All(SettingsTabs.For(Designs.Fluent), t => Assert.Contains(SettingsSearch.Catalogue, e => e.Tab == t.Code));
        Assert.Equal(2, SettingsSearch.Catalogue.Count(e => SettingsSearch.IsOwnPage(e.Tab)));
        // Profiles sits where 2.39 put it: on Account & sync.
        Assert.Equal(SettingsTabs.Account, SettingsSearch.Entry("profiles")!.Tab);
        Assert.Equal("About — its own page in the menu", SettingsSearch.Where(SettingsSearch.Entry("about")!));
    }
}
