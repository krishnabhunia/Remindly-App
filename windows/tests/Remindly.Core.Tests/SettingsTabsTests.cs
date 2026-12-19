using System.Text.Json.Nodes;
using Remindly.Core;
using Remindly.Core.Sync;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>2.39: Settings in tabs on top (option A), opening on the tab used last.</summary>
public class SettingsTabsTests
{
    private static readonly string[] Five = { "General", "Appearance", "Tasks & lists", "Alerts", "Account & sync" };

    // Design A: the five tabs plus Typing before Account & sync (check before adding, approved 19 Dec 2026).
    private static readonly string[] Six = { "General", "Appearance", "Tasks & lists", "Alerts", "Typing", "Account & sync" };

    [Fact]
    public void Design_A_has_six_tabs_because_Bin_and_About_are_pages_of_their_own_and_it_has_Typing()
    {
        Assert.Equal(Six, SettingsTabs.For(Designs.Fluent).Select(t => t.Label));
        Assert.Equal(new[] { SettingsTabs.General, SettingsTabs.Appearance, SettingsTabs.Tasks, SettingsTabs.Alerts, SettingsTabs.Typing, SettingsTabs.Account },
            SettingsTabs.For(Designs.Fluent).Select(t => t.Code));
        Assert.Equal(Six, SettingsTabs.For(null).Select(t => t.Label));   // an unknown design is design A
        Assert.Equal(new[] { SettingsTabs.SecTyping }, SettingsTabs.Sections(SettingsTabs.Typing, Designs.Fluent));
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize(SettingsTabs.Typing, Designs.Board));   // B, C and D have no Typing tab
        Assert.Equal("Typing", SettingsTabs.Label(SettingsTabs.Typing));
    }

    [Theory]
    [InlineData(Designs.Board)]
    [InlineData(Designs.Command)]
    [InlineData(Designs.Hub)]
    public void Designs_B_C_and_D_keep_Bin_and_About_inside_Settings_as_two_more_tabs(string design)
    {
        Assert.Equal(Five.Concat(new[] { "Bin", "About & updates" }), SettingsTabs.For(design).Select(t => t.Label));
        Assert.Equal(SettingsTabs.Bin, SettingsTabs.For(design)[5].Code);
        Assert.Equal(SettingsTabs.About, SettingsTabs.For(design)[6].Code);
    }

    [Fact]
    public void Settings_opens_on_General_until_a_tab_was_used_and_on_a_tab_the_design_has()
    {
        Assert.Equal(SettingsTabs.General, SettingsTabs.Default);
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize(null, Designs.Fluent));
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize("", Designs.Fluent));
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize("nonsense", Designs.Board));
        Assert.Equal(SettingsTabs.Alerts, SettingsTabs.Normalize(" alerts ", Designs.Fluent));
        Assert.Equal(SettingsTabs.Account, SettingsTabs.Normalize("ACCOUNT", Designs.Hub));
        // Bin and About & updates are tabs only where Settings holds them.
        Assert.Equal(SettingsTabs.Bin, SettingsTabs.Normalize(SettingsTabs.Bin, Designs.Board));
        Assert.Equal(SettingsTabs.About, SettingsTabs.Normalize(SettingsTabs.About, Designs.Command));
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize(SettingsTabs.Bin, Designs.Fluent));
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize(SettingsTabs.About, Designs.Fluent));
        Assert.Equal("Tasks & lists", SettingsTabs.Label(SettingsTabs.Tasks));
        Assert.Equal("About & updates", SettingsTabs.Label("about"));
        Assert.Equal("General", SettingsTabs.Label("nonsense"));
    }

    [Fact]
    public void Every_section_sits_on_one_tab()
    {
        Assert.Equal(new[] { SettingsTabs.SecGeneral, SettingsTabs.SecPhone }, SettingsTabs.Sections(SettingsTabs.General, Designs.Fluent));
        Assert.Equal(new[] { SettingsTabs.SecAppearance }, SettingsTabs.Sections(SettingsTabs.Appearance, Designs.Fluent));
        Assert.Equal(new[] { SettingsTabs.SecSharing }, SettingsTabs.Sections(SettingsTabs.Tasks, Designs.Fluent));
        Assert.Equal(new[] { SettingsTabs.SecPopups }, SettingsTabs.Sections(SettingsTabs.Alerts, Designs.Fluent));
        Assert.Equal(new[] { SettingsTabs.SecAccount, SettingsTabs.SecProfiles, SettingsTabs.SecBackup }, SettingsTabs.Sections(SettingsTabs.Account, Designs.Fluent));
        Assert.Equal(new[] { SettingsTabs.SecBin }, SettingsTabs.Sections(SettingsTabs.Bin, Designs.Board));
        Assert.Equal(new[] { SettingsTabs.SecUpdates, SettingsTabs.SecAbout }, SettingsTabs.Sections(SettingsTabs.About, Designs.Board));
    }

    [Fact]
    public void No_tab_is_empty_and_no_section_is_left_without_a_tab_in_any_design()
    {
        foreach (var design in Designs.All.Select(d => d.Code))
        {
            var tabs = SettingsTabs.For(design).Select(t => t.Code).ToList();
            Assert.Equal(tabs.Count, tabs.Distinct().Count());
            foreach (var tab in tabs) Assert.NotEmpty(SettingsTabs.Sections(tab, design));
            foreach (var section in SettingsTabs.AllSections(design)) Assert.Contains(SettingsTabs.TabOf(section), tabs);
            Assert.Equal(SettingsTabs.AllSections(design).Count, tabs.Sum(t => SettingsTabs.Sections(t, design).Count));
        }
        // Design A shows no Bin, Updates or About section in Settings.
        Assert.DoesNotContain(SettingsTabs.SecBin, SettingsTabs.AllSections(Designs.Fluent));
        Assert.DoesNotContain(SettingsTabs.SecUpdates, SettingsTabs.AllSections(Designs.Fluent));
        Assert.DoesNotContain(SettingsTabs.SecAbout, SettingsTabs.AllSections(Designs.Fluent));
    }

    [Fact]
    public void The_tab_used_last_is_kept_after_reopening()
    {
        Assert.Equal("", new AppSettings().SettingsTab);
        Assert.Equal("", Json.Deserialize("{\"settings\":{}}")!.Settings.SettingsTab);
        var data = new RemindlyData { Settings = new AppSettings { SettingsTab = SettingsTabs.Alerts } };
        var reopened = Json.Deserialize(Json.Serialize(data))!.Settings;
        Assert.Equal(SettingsTabs.Alerts, SettingsTabs.Normalize(reopened.SettingsTab, Designs.Fluent));
        // A tab remembered in design B that design A lacks opens General there, and is still remembered for design B.
        var inB = new AppSettings { SettingsTab = SettingsTabs.Bin };
        Assert.Equal(SettingsTabs.General, SettingsTabs.Normalize(inB.SettingsTab, Designs.Fluent));
        Assert.Equal(SettingsTabs.Bin, SettingsTabs.Normalize(inB.SettingsTab, Designs.Board));
    }

    [Fact]
    public void The_tab_used_last_stays_on_this_PC_during_cloud_sync_and_backup_import()
    {
        var local = new RemindlyData { Settings = new AppSettings
        {
            SettingsTab = SettingsTabs.Account,
            TaskLists = new() { new TaskList { Id = 42, Name = "Work", CreatedAt = 100, UpdatedAt = 100 } },
        } };
        var remote = new CloudDocument("app", """{"settingsUpdatedAt":50,"taskLists":[],"shopLists":[]}""", 50, 71);
        var plan = CloudListSettings.Reconcile(remote, local.Settings, 200);
        Assert.Null(JsonNode.Parse(plan.Upload!.Json)!["settingsTab"]);
        DataStore.MergeInto(local, new RemindlyData { Settings = plan.Incoming }, 200);
        Assert.Equal(SettingsTabs.Account, local.Settings.SettingsTab);

        DataStore.MergeInto(local, new RemindlyData { Settings = new AppSettings { SettingsTab = SettingsTabs.Alerts } }, 300);
        Assert.Equal(SettingsTabs.Account, local.Settings.SettingsTab);
    }
}
