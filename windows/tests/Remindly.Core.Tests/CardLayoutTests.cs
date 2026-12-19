using Remindly.Core;
using Remindly.Core.Sync;
using System.Text.Json.Nodes;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 9 (approved 20 Dec 2026): four layouts for list and task cards, chosen in Settings; design A only.</summary>
public class CardLayoutTests
{
    [Fact]
    public void Five_choices_in_the_order_of_the_designs_with_Compact_rows_as_the_default()
    {
        Assert.Equal(new[] { CardLayouts.Rows, CardLayouts.Tiles, CardLayouts.Panes, CardLayouts.Board, CardLayouts.Classic },
            CardLayouts.All.Select(l => l.Code));
        Assert.Equal(new[] { "A", "B", "C", "D", "" }, CardLayouts.All.Select(l => l.Letter));
        Assert.Equal(CardLayouts.Rows, CardLayouts.Default);
        Assert.Equal("A · Compact rows (default)", CardLayouts.Label(CardLayouts.Info(CardLayouts.Rows)));
        Assert.Equal("C · Two panes", CardLayouts.Label(CardLayouts.Info(CardLayouts.Panes)));
        Assert.Equal("Classic", CardLayouts.Label(CardLayouts.Info(CardLayouts.Classic)));
        Assert.All(CardLayouts.All, l => Assert.False(string.IsNullOrWhiteSpace(l.Blurb)));
        Assert.Equal(CardLayouts.All.Count, CardLayouts.All.Select(l => l.Code).Distinct().Count());
    }

    [Fact]
    public void An_unknown_or_missing_choice_is_the_default_and_a_known_one_is_read_in_any_letter_case()
    {
        Assert.Equal(CardLayouts.Rows, CardLayouts.Normalize(null));
        Assert.Equal(CardLayouts.Rows, CardLayouts.Normalize(""));
        Assert.Equal(CardLayouts.Rows, CardLayouts.Normalize("gallery"));
        Assert.Equal(CardLayouts.Board, CardLayouts.Normalize(" board "));
        Assert.Equal(CardLayouts.Classic, CardLayouts.Normalize("classic"));
        Assert.Equal(CardLayouts.Rows, CardLayouts.Info("nothing").Code);
    }

    [Fact]
    public void Only_design_A_draws_the_new_layouts()
    {
        foreach (var layout in CardLayouts.All) Assert.Equal(layout.Code, CardLayouts.Effective(Designs.Fluent, layout.Code));
        Assert.Equal(CardLayouts.Rows, CardLayouts.Effective(Designs.Fluent, null));
        foreach (var design in new[] { Designs.Board, Designs.Command, Designs.Hub })
            foreach (var layout in CardLayouts.All)
                Assert.Equal(CardLayouts.Classic, CardLayouts.Effective(design, layout.Code));
    }

    [Fact]
    public void Two_panes_and_Board_use_the_compact_row_wherever_a_list_is_one_card_among_others()
    {
        Assert.Equal(CardLayouts.Rows, CardLayouts.ListStyle(CardLayouts.Rows));
        Assert.Equal(CardLayouts.Tiles, CardLayouts.ListStyle(CardLayouts.Tiles));
        Assert.Equal(CardLayouts.Rows, CardLayouts.ListStyle(CardLayouts.Panes));
        Assert.Equal(CardLayouts.Rows, CardLayouts.ListStyle(CardLayouts.Board));
        Assert.Equal(CardLayouts.Classic, CardLayouts.ListStyle(CardLayouts.Classic));

        Assert.Equal(CardLayouts.Rows, CardLayouts.TaskStyle(CardLayouts.Rows));
        Assert.Equal(CardLayouts.Tiles, CardLayouts.TaskStyle(CardLayouts.Tiles));
        Assert.Equal(CardLayouts.Panes, CardLayouts.TaskStyle(CardLayouts.Panes));
        Assert.Equal(CardLayouts.Rows, CardLayouts.TaskStyle(CardLayouts.Board));
        Assert.Equal(CardLayouts.Classic, CardLayouts.TaskStyle(CardLayouts.Classic));
    }

    [Fact]
    public void The_date_tag_says_overdue_today_later_or_nothing()
    {
        long now = T.At(2026, 12, 20, 10, 0);
        Assert.Equal(CardLayouts.DueNone, CardLayouts.DueTone(null, false, now, zone: T.Zone));
        Assert.Equal(CardLayouts.DueOverdue, CardLayouts.DueTone(T.At(2026, 12, 18, 9), false, now, zone: T.Zone));
        Assert.Equal(CardLayouts.DueOverdue, CardLayouts.DueTone(now - 1, false, now, zone: T.Zone));
        Assert.Equal(CardLayouts.DueToday, CardLayouts.DueTone(now, false, now, zone: T.Zone));
        Assert.Equal(CardLayouts.DueToday, CardLayouts.DueTone(T.At(2026, 12, 20, 23, 59), false, now, zone: T.Zone));
        Assert.Equal(CardLayouts.DueLater, CardLayouts.DueTone(T.At(2026, 12, 21, 0, 0), false, now, zone: T.Zone));
        Assert.Equal(CardLayouts.DueLater, CardLayouts.DueTone(T.At(2026, 12, 24, 9), false, now, zone: T.Zone));
        // A Done task's date is never red: it is plain.
        Assert.Equal(CardLayouts.DueNone, CardLayouts.DueTone(T.At(2026, 12, 18, 9), true, now, zone: T.Zone));
        // Inside Today's Pending every card reads today's date (2.38), whatever the stored date is.
        Assert.Equal(CardLayouts.DueToday, CardLayouts.DueTone(T.At(2026, 12, 18, 9), false, now, asToday: true, zone: T.Zone));
        Assert.Equal(CardLayouts.DueToday, CardLayouts.DueTone(null, false, now, asToday: true, zone: T.Zone));
    }

    [Fact]
    public void Progress_reads_the_same_in_the_bar_the_ring_and_the_words()
    {
        Assert.Equal(0, CardLayouts.Fraction(0, 0));
        Assert.Equal(0, CardLayouts.Fraction(0, 21));
        Assert.Equal(1.0 / 3, CardLayouts.Fraction(2, 6), 6);
        Assert.Equal(1, CardLayouts.Fraction(6, 6));
        Assert.Equal(1, CardLayouts.Fraction(9, 6));

        Assert.Equal("0%", CardLayouts.Percent(0, 0));
        Assert.Equal("0%", CardLayouts.Percent(0, 21));
        Assert.Equal("17%", CardLayouts.Percent(4, 24));
        Assert.Equal("33%", CardLayouts.Percent(2, 6));
        Assert.Equal("100%", CardLayouts.Percent(6, 6));
        // One of a thousand done is not "0%", and all but one done is not "100%".
        Assert.Equal("1%", CardLayouts.Percent(1, 1000));
        Assert.Equal("99%", CardLayouts.Percent(999, 1000));

        Assert.Equal("No tasks yet", CardLayouts.Counts(0, 0));
        Assert.Equal("0 of 21 done · 21 active", CardLayouts.Counts(0, 21));
        Assert.Equal("2 of 6 done · 4 active", CardLayouts.Counts(2, 6));
        Assert.Equal("6 of 6 done · 0 active", CardLayouts.Counts(6, 6));
    }

    [Fact]
    public void A_preview_shows_the_first_tasks_and_counts_the_rest()
    {
        Assert.Equal((0, 0), CardLayouts.Preview(0, CardLayouts.BoardPreview));
        Assert.Equal((3, 0), CardLayouts.Preview(3, CardLayouts.BoardPreview));
        Assert.Equal((5, 0), CardLayouts.Preview(5, CardLayouts.BoardPreview));
        Assert.Equal((5, 16), CardLayouts.Preview(21, CardLayouts.BoardPreview));
        Assert.Equal((2, 19), CardLayouts.Preview(21, CardLayouts.TilePreview));
        Assert.Equal((0, 4), CardLayouts.Preview(4, 0));
        Assert.Equal((0, 0), CardLayouts.Preview(-3, 5));

        Assert.Equal("", CardLayouts.MoreLabel(0, 0));
        Assert.Equal("+ 16 more", CardLayouts.MoreLabel(16, 0));
        Assert.Equal("2 done", CardLayouts.MoreLabel(0, 2));
        Assert.Equal("+ 15 more · 4 done", CardLayouts.MoreLabel(15, 4));
    }

    [Fact]
    public void The_choice_is_saved_healed_and_starts_as_Compact_rows()
    {
        Assert.Equal(CardLayouts.Rows, new AppSettings().CardLayout);
        Assert.Equal(CardLayouts.Rows, Json.Deserialize("{\"settings\":{}}")!.Settings.CardLayout);
        var data = new RemindlyData { Settings = new AppSettings { CardLayout = CardLayouts.Board } };
        Assert.Equal(CardLayouts.Board, Json.Deserialize(Json.Serialize(data))!.Settings.CardLayout);
        var odd = DataStore.Heal(new RemindlyData { Settings = new AppSettings { CardLayout = "sideways" } }, 100).Settings;
        Assert.Equal(CardLayouts.Rows, odd.CardLayout);
        var lower = DataStore.Heal(new RemindlyData { Settings = new AppSettings { CardLayout = "tiles" } }, 100).Settings;
        Assert.Equal(CardLayouts.Tiles, lower.CardLayout);
    }

    [Fact]
    public void The_choice_stays_on_this_PC_during_cloud_sync_and_backup_import()
    {
        var local = new RemindlyData { Settings = new AppSettings
        {
            CardLayout = CardLayouts.Panes,
            TaskLists = new() { new TaskList { Id = 42, Name = "Work", CreatedAt = 100, UpdatedAt = 100 } },
        } };
        var remote = new CloudDocument("app", """{"settingsUpdatedAt":50,"taskLists":[],"shopLists":[],"phoneOnlyFlag":true}""", 50, 71);
        var plan = CloudListSettings.Reconcile(remote, local.Settings, 200);
        var uploaded = JsonNode.Parse(plan.Upload!.Json)!;
        Assert.Null(uploaded["cardLayout"]);
        Assert.True(uploaded["phoneOnlyFlag"]!.GetValue<bool>());
        DataStore.MergeInto(local, new RemindlyData { Settings = plan.Incoming }, 200);
        Assert.Equal(CardLayouts.Panes, local.Settings.CardLayout);

        var backup = new RemindlyData { Settings = new AppSettings { CardLayout = CardLayouts.Classic } };
        DataStore.MergeInto(local, backup, 300);
        Assert.Equal(CardLayouts.Panes, local.Settings.CardLayout);
    }

    [Fact]
    public void Settings_search_finds_the_card_layouts_by_name_and_by_related_words()
    {
        var entry = SettingsSearch.Entry("cards");
        Assert.NotNull(entry);
        Assert.Equal(SettingsTabs.Appearance, entry!.Tab);
        foreach (var words in new[] { "cards", "tiles", "board", "two panes", "compact", "kanban", "classic" })
            Assert.Contains(SettingsSearch.Find(words), h => h.Entry.Id == "cards");
        // It sits right after Action icons, in the order of the page.
        var order = SettingsSearch.Catalogue.Select(e => e.Id).ToList();
        Assert.Equal(order.IndexOf("icons") + 1, order.IndexOf("cards"));
    }
}
