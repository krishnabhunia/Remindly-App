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
        Assert.Equal((2, 19), CardLayouts.Preview(21, 2));
        Assert.Equal((0, 4), CardLayouts.Preview(4, 0));
        Assert.Equal((0, 0), CardLayouts.Preview(-3, 5));

        Assert.Equal("", CardLayouts.MoreLabel(0, 0));
        Assert.Equal("+ 16 more", CardLayouts.MoreLabel(16, 0));
        Assert.Equal("2 done", CardLayouts.MoreLabel(0, 2));
        Assert.Equal("+ 15 more · 4 done", CardLayouts.MoreLabel(15, 4));
    }

    // ── Round 9c (approved 20 Dec 2026): one line of facts, left aligned in columns ──

    [Fact]
    public void Counts_are_two_tags_and_a_zero_is_never_shown()
    {
        Assert.Equal("4 active", CardLayouts.ActiveText(2, 6));
        Assert.Equal("2 done", CardLayouts.DoneText(2, 6));
        Assert.Equal("21 active", CardLayouts.ActiveText(0, 21));
        Assert.Equal("", CardLayouts.DoneText(0, 21));          // nothing done: no "0 done"
        Assert.Equal("0 active", CardLayouts.ActiveText(6, 6));  // all done still says what is left
        Assert.Equal("6 done", CardLayouts.DoneText(6, 6));
        Assert.Equal("", CardLayouts.ActiveText(0, 0));          // no tasks: "No tasks yet" stands instead
        Assert.Equal("", CardLayouts.DoneText(0, 0));
        Assert.Equal("No tasks yet", CardLayouts.NoTasks);
        Assert.Equal(CardLayouts.NoTasks, CardLayouts.Counts(0, 0));
        Assert.Equal("6 done", CardLayouts.DoneText(9, 6));      // never more done than there are
    }

    [Fact]
    public void A_line_with_room_shows_everything()
    {
        var tags = new double[] { 120, 80 };
        Assert.Equal(new CardLayouts.LineFit(200, true, 2), CardLayouts.Fit(1000, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(200, true, 2), CardLayouts.Fit(850, 200, 96, 300, 150, tags, 44));   // exactly enough
        // Not measured yet: nothing is hidden before the width is known.
        Assert.Equal(new CardLayouts.LineFit(200, true, 2), CardLayouts.Fit(0, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(200, true, 2), CardLayouts.Fit(double.NaN, 200, 96, 300, 150, tags, 44));
        // A line without a progress bar never says it shows one.
        Assert.Equal(new CardLayouts.LineFit(200, false, 2), CardLayouts.Fit(1000, 200, 96, 300, 0, tags, 44));
    }

    [Fact]
    public void A_short_line_gives_way_in_order_bar_then_tags_then_the_name()
    {
        var tags = new double[] { 120, 80 };
        // 1. The progress bar steps aside; every tag stays.
        Assert.Equal(new CardLayouts.LineFit(200, false, 2), CardLayouts.Fit(849, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(200, false, 2), CardLayouts.Fit(700, 200, 96, 300, 150, tags, 44));
        // 2. Tags fold from the end; the "+n" tag needs its own room.
        Assert.Equal(new CardLayouts.LineFit(200, false, 1), CardLayouts.Fit(699, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(200, false, 1), CardLayouts.Fit(664, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(200, false, 0), CardLayouts.Fit(663, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(200, false, 0), CardLayouts.Fit(544, 200, 96, 300, 150, tags, 44));
        // 3. Only then the name is trimmed, and never below its least width.
        Assert.Equal(new CardLayouts.LineFit(199, false, 0), CardLayouts.Fit(543, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(100, false, 0), CardLayouts.Fit(444, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(96, false, 0), CardLayouts.Fit(440, 200, 96, 300, 150, tags, 44));
        // 4. With the name at its least the line says how much it is still short of: the last cell gives that up.
        Assert.Equal(new CardLayouts.LineFit(96, false, 0, 1), CardLayouts.Fit(439, 200, 96, 300, 150, tags, 44));
        Assert.Equal(new CardLayouts.LineFit(96, false, 0, 140), CardLayouts.Fit(300, 200, 96, 300, 150, tags, 44));
        Assert.Equal(0, CardLayouts.Fit(444, 200, 96, 300, 150, tags, 44).Short);
        // Without tags there is no "+n" to leave room for.
        Assert.Equal(new CardLayouts.LineFit(150, false, 0), CardLayouts.Fit(450, 200, 96, 300, 0, Array.Empty<double>(), 44));
        // A name that is shorter than the least width is not made wider.
        Assert.Equal(new CardLayouts.LineFit(60, false, 0, 260), CardLayouts.Fit(100, 60, 96, 300, 0, Array.Empty<double>(), 44));
    }

    [Fact]
    public void A_folded_line_never_needs_more_room_than_it_has_once_the_last_cell_gave_up_what_is_short()
    {
        var random = new Random(946);
        for (int run = 0; run < 400; run++)
        {
            var tags = Enumerable.Range(0, random.Next(0, 6)).Select(_ => (double)random.Next(30, 260)).ToArray();
            double name = random.Next(96, 360), cells = random.Next(0, 420), bar = random.Next(0, 2) * 170, width = random.Next(120, 1400);
            var fit = CardLayouts.Fit(width, name, 96, cells, bar, tags, 44);
            double used = fit.NameWidth + cells + (fit.Bar ? bar : 0) + tags.Take(fit.Tags).Sum() + (fit.Tags < tags.Length ? 44 : 0);
            Assert.InRange(fit.Tags, 0, tags.Length);
            Assert.True(fit.NameWidth <= name);
            Assert.True(used - fit.Short <= width + 0.001, $"run {run}: {used} of {width}");
            // Nothing is taken from the cells while the name still has width to give, or while the line fits.
            if (fit.Short > 0) Assert.True(fit.NameWidth <= 96 && fit.Tags == 0 && !fit.Bar && used > width);
            Assert.True(fit.Short >= 0);
            // The name is trimmed only when every tag is folded and the bar is gone.
            if (fit.NameWidth < name) Assert.True(fit.Tags == 0 && !fit.Bar);
            // Tags are folded only when the bar is gone.
            if (fit.Tags < tags.Length) Assert.False(fit.Bar);
        }
    }

    [Fact]
    public void A_line_still_too_long_lets_its_cells_give_way_from_the_end_then_the_name()
    {
        var cells = new double[] { 120, 170 };
        // Nothing short: nothing changes.
        Same(96, new double[] { 120, 170 }, CardLayouts.Squeeze(96, cells, 0));
        Same(96, new double[] { 120, 170 }, CardLayouts.Squeeze(96, cells, -5));
        // The last cell is trimmed while at least 40 px of it stays.
        Same(96, new double[] { 120, 140 }, CardLayouts.Squeeze(96, cells, 30));
        Same(96, new double[] { 120, 40 }, CardLayouts.Squeeze(96, cells, 130));
        // Less than that left: it steps aside whole, and the cell before it keeps its width.
        Same(96, new double[] { 120, 0 }, CardLayouts.Squeeze(96, cells, 131));
        Same(96, new double[] { 120, 0 }, CardLayouts.Squeeze(96, cells, 170));
        // Then the cell before it, by the same rule.
        Same(96, new double[] { 90, 0 }, CardLayouts.Squeeze(96, cells, 200));
        Same(96, new double[] { 0, 0 }, CardLayouts.Squeeze(96, cells, 264));
        // Only with every cell gone does the name give more, never below 48 px.
        Same(86, new double[] { 0, 0 }, CardLayouts.Squeeze(96, cells, 300));
        Same(48, new double[] { 0, 0 }, CardLayouts.Squeeze(96, cells, 900));
        // An empty cell (a task without a date) is passed over; a short name is not made wider.
        Same(30, new double[] { 0, 130 }, CardLayouts.Squeeze(30, new double[] { 0, 170 }, 40));
        Same(96, Array.Empty<double>(), CardLayouts.Squeeze(96, Array.Empty<double>(), 0));

        static void Same(double name, double[] cells, (double Name, double[] Cells) fit)
        {
            Assert.Equal(name, fit.Name);
            Assert.Equal(cells, fit.Cells);
        }
    }

    [Fact]
    public void A_squeezed_line_gives_back_exactly_what_was_short_or_more()
    {
        var random = new Random(2046);
        for (int run = 0; run < 300; run++)
        {
            var cells = Enumerable.Range(0, random.Next(0, 4)).Select(_ => (double)random.Next(0, 3) * random.Next(40, 200)).ToArray();
            double name = random.Next(48, 200), shortBy = random.Next(0, 700);
            var (shown, kept) = CardLayouts.Squeeze(name, cells, shortBy);
            double freed = name - shown + cells.Sum() - kept.Sum();
            // Enough is freed unless everything is already at its floor.
            Assert.True(freed >= shortBy - 0.001 || (kept.All(cell => cell == 0) && shown <= 48), $"run {run}");
            for (int i = 0; i < cells.Length; i++) Assert.True(kept[i] == 0 || (kept[i] >= Math.Min(cells[i], 40) && kept[i] <= cells[i]), $"run {run}, cell {i}");
            Assert.InRange(shown, Math.Min(name, 48), name);
        }
    }

    [Fact]
    public void The_plus_tag_counts_the_folded_tags()
    {
        Assert.Equal("", CardLayouts.MoreTags(0));
        Assert.Equal("+1", CardLayouts.MoreTags(1));
        Assert.Equal("+3", CardLayouts.MoreTags(3));
        Assert.Equal("", CardLayouts.MoreTags(-2));
    }

    [Fact]
    public void A_column_is_as_wide_as_its_widest_value_within_limits()
    {
        Assert.Equal(210, CardLayouts.Column(new double[] { 140, 210, 180 }, 160, 320));
        Assert.Equal(160, CardLayouts.Column(new double[] { 90, 120 }, 160, 320));   // not narrower than the least
        Assert.Equal(320, CardLayouts.Column(new double[] { 500 }, 160, 320));       // not wider than the most
        Assert.Equal(160, CardLayouts.Column(Array.Empty<double>(), 160, 320));
        // A list one level in starts 24 px further right, so its name column is 24 px narrower and the counts line up.
        Assert.Equal(186, CardLayouts.Column(new double[] { 210 }, 160, 320, 24));
        Assert.Equal(CardLayouts.MinName, CardLayouts.Column(new double[] { 170 }, 160, 320, 192));
    }

    [Fact]
    public void A_board_card_shows_the_day_added_without_the_time()
    {
        Assert.Equal("Added Tue, 08 Dec", CardLayouts.AddedDay("Added Tue, 08 Dec, 19:05"));
        Assert.Equal("Added 08 Dec 2025", CardLayouts.AddedDay("Added 08 Dec 2025, 07:40"));
        Assert.Equal("Added Tue, 08 Dec", CardLayouts.AddedDay("Added Tue, 08 Dec"));   // no time: unchanged
        Assert.Equal("", CardLayouts.AddedDay(""));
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
